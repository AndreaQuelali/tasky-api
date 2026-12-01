using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tasky.Application.Auth;
using Tasky.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Tasky.Api.Tests;

/// <summary>API levantada contra un PostgreSQL real (Testcontainers) con las migraciones aplicadas.</summary>
public sealed class TaskyApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SigningKey = "clave-de-pruebas-con-al-menos-32-bytes-0123456789";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public FakeEmailSender Emails { get; } = new();

    async Task IAsyncLifetime.InitializeAsync()
    {
        await _postgres.StartAsync();

        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TaskyDbContext>().Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("RateLimiting:AuthPermitLimit", "100000");
        builder.UseSetting("RateLimiting:RefreshPermitLimit", "100000");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }
}

/// <summary>Captura los correos de recuperación en lugar de enviarlos.</summary>
public sealed class FakeEmailSender : IEmailSender
{
    private readonly List<(string Email, string Url)> _sent = [];

    public IReadOnlyList<(string Email, string Url)> Sent
    {
        get
        {
            lock (_sent)
            {
                return [.. _sent];
            }
        }
    }

    public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken ct)
    {
        lock (_sent)
        {
            _sent.Add((email, resetUrl));
        }

        return Task.CompletedTask;
    }
}

[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<TaskyApiFactory>
{
    public const string Name = "api";
}
