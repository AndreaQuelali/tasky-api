namespace Tasky.Application.Auth;

public interface IAuthService
{
    Task<AuthResult<AuthSession>> RegisterAsync(RegisterRequest request, CancellationToken ct);

    Task<AuthResult<AuthSession>> LoginAsync(LoginRequest request, CancellationToken ct);

    Task<AuthResult<AuthSession>> RefreshAsync(string? refreshToken, CancellationToken ct);

    Task LogoutAsync(string? refreshToken, CancellationToken ct);

    Task<UserDto?> GetUserAsync(Guid userId, CancellationToken ct);

    /// <summary>Envía el correo de recuperación si el correo existe. No revela si existe.</summary>
    Task ForgotPasswordAsync(string email, CancellationToken ct);

    Task<AuthResult<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);
}

public sealed record AccessToken(string Value, int ExpiresInSeconds);

public interface ITokenService
{
    AccessToken CreateAccessToken(UserDto user);

    /// <summary>Genera un valor opaco aleatorio (64 bytes, base64url).</summary>
    string GenerateRefreshToken();

    /// <summary>SHA-256 en hexadecimal del valor del refresh token.</summary>
    string HashRefreshToken(string token);
}

public interface IEmailSender
{
    Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken ct);
}
