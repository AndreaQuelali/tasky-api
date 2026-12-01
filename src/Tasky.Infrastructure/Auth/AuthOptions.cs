namespace Tasky.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Clave HS256 (mínimo 32 bytes). Nunca se versiona: user-secrets o variable de entorno.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public string Issuer { get; set; } = "tasky-api";

    public string Audience { get; set; } = "tasky-web";

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 7;
}

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 1025;

    public string From { get; set; } = "Tasky <no-reply@tasky.local>";
}

public sealed class WebOptions
{
    public const string SectionName = "Web";

    /// <summary>URL base de tasky-web, usada para construir el enlace de recuperación.</summary>
    public string BaseUrl { get; set; } = "http://localhost:5173";
}
