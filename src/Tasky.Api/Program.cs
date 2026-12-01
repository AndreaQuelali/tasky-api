using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Tasky.Api.Endpoints;
using Tasky.Api.OpenApi;
using Tasky.Application;
using Tasky.Infrastructure;
using Tasky.Infrastructure.Auth;
using Tasky.Infrastructure.Persistence;

// Logger mínimo para capturar errores de arranque antes de cargar la configuración.
Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, configuration) => configuration
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture));

    var connectionString = builder.Configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("Falta la cadena de conexión 'ConnectionStrings:Postgres'.");

    var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
    if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
    {
        throw new InvalidOperationException(
            "Falta 'Jwt:SigningKey' o tiene menos de 32 bytes. Configúrala con 'dotnet user-secrets' o la variable Jwt__SigningKey.");
    }

    builder.Services
        .AddApplication()
        .AddInfrastructure(connectionString, builder.Configuration);

    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer<BearerSecurityTransformer>();
        options.AddOperationTransformer<BearerSecurityTransformer>();
    });

    // Los enums se serializan como texto.
    builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
            };
        });
    builder.Services.AddAuthorization();

    // Rate limiting por IP: 5/min en login, registro y recuperación; 30/min en refresh.
    var authLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 5);
    var refreshLimit = builder.Configuration.GetValue("RateLimiting:RefreshPermitLimit", 30);
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy(AuthEndpoints.AuthRateLimitPolicy, http => PerIpPolicy(http, authLimit));
        options.AddPolicy(AuthEndpoints.RefreshRateLimitPolicy, http => PerIpPolicy(http, refreshLimit));
    });

    // El frontend (tasky-web) corre en otro origen; AllowCredentials es necesario para la cookie del refresh token.
    var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    builder.Services.AddCors(options =>
        options.AddPolicy("Frontend", policy => policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

    var app = builder.Build();

    if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
    {
        app.UseHsts();
        app.UseHttpsRedirection();
    }

    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseSerilogRequestLogging();
    app.UseCors("Frontend");
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();

        // Las migraciones se aplican solas solo en Development; en otros entornos van a mano o en el pipeline.
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TaskyDbContext>().Database.MigrateAsync();
    }

    // /health/live: el proceso responde. /health: además comprueba la base de datos.
    app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    app.MapHealthChecks("/health");
    app.MapAuthEndpoints();

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "La aplicación se detuvo de forma inesperada");
}
finally
{
    Log.CloseAndFlush();
}

static RateLimitPartition<string> PerIpPolicy(HttpContext http, int permitLimit) =>
    RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });

// Necesario para que los tests de integración (WebApplicationFactory) puedan referenciar Program.
public partial class Program;
