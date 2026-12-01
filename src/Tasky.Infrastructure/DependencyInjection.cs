using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tasky.Application.Auth;
using Tasky.Infrastructure.Auth;
using Tasky.Infrastructure.Persistence;

namespace Tasky.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registra EF Core con PostgreSQL, Identity, los servicios de autenticación y el health check.</summary>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, string connectionString, IConfiguration configuration)
    {
        services.AddDbContext<TaskyDbContext>(options => options.UseNpgsql(connectionString));

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddEntityFrameworkStores<TaskyDbContext>()
            .AddDefaultTokenProviders();

        // El enlace de recuperación es válido 1 hora.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));

        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName));
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddOptions<WebOptions>().Bind(configuration.GetSection(WebOptions.SectionName));

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();

        services.AddHealthChecks()
            .AddDbContextCheck<TaskyDbContext>(name: "postgres", tags: ["ready"]);

        return services;
    }
}
