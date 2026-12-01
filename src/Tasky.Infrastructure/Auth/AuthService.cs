using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tasky.Application.Auth;
using Tasky.Domain.Auth;
using Tasky.Infrastructure.Persistence;

namespace Tasky.Infrastructure.Auth;

public sealed partial class AuthService(
    UserManager<ApplicationUser> users,
    TaskyDbContext db,
    ITokenService tokens,
    IEmailSender emailSender,
    IOptions<JwtOptions> jwtOptions,
    IOptions<WebOptions> webOptions,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    public async Task<AuthResult<AuthSession>> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var normalizedEmail = NormalizeEmail(request.Email);

        if (await users.FindByEmailAsync(normalizedEmail) is not null)
        {
            return AuthResult<AuthSession>.Failure(AuthError.EmailTaken);
        }

        var user = new ApplicationUser
        {
            UserName = normalizedEmail,
            Email = normalizedEmail,
            FullName = request.FullName.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };

        var created = await users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            if (created.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
            {
                return AuthResult<AuthSession>.Failure(AuthError.EmailTaken);
            }

            return AuthResult<AuthSession>.ValidationFailure(new Dictionary<string, string[]>
            {
                ["password"] = [.. created.Errors.Select(e => e.Description)],
            });
        }

        return AuthResult<AuthSession>.Success(await IssueSessionAsync(user, ct));
    }

    public async Task<AuthResult<AuthSession>> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(NormalizeEmail(request.Email));
        if (user is null)
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidCredentials);
        }

        // Una cuenta bloqueada responde igual que una contraseña incorrecta (sin enumeración).
        if (await users.IsLockedOutAsync(user))
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidCredentials);
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            return AuthResult<AuthSession>.Failure(AuthError.InvalidCredentials);
        }

        await users.ResetAccessFailedCountAsync(user);
        return AuthResult<AuthSession>.Success(await IssueSessionAsync(user, ct));
    }

    public async Task<AuthResult<AuthSession>> RefreshAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidToken);
        }

        var now = clock.GetUtcNow();
        var hash = tokens.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (stored is null)
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidToken);
        }

        if (stored.IsRevoked)
        {
            // Reutilización de un token ya rotado o cerrado: se asume robo y se cierran todas las sesiones.
            await RevokeAllAsync(stored.UserId, now, ct);
            LogTokenReuse(stored.UserId);
            return AuthResult<AuthSession>.Failure(AuthError.InvalidToken);
        }

        if (stored.IsExpired(now))
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidToken);
        }

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null)
        {
            return AuthResult<AuthSession>.Failure(AuthError.InvalidToken);
        }

        var (session, replacement) = BuildSession(user, now);
        stored.Revoke(now, replacement.Id);
        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(ct);

        return AuthResult<AuthSession>.Success(session);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            return;
        }

        var hash = tokens.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is { IsRevoked: false })
        {
            stored.Revoke(clock.GetUtcNow());
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserDto?> GetUserAsync(Guid userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null ? null : ToDto(user);
    }

    public async Task ForgotPasswordAsync(string email, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(NormalizeEmail(email));
        if (user is null)
        {
            return;
        }

        try
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var baseUrl = webOptions.Value.BaseUrl.TrimEnd('/');
            var url = $"{baseUrl}/reset-password?email={Uri.EscapeDataString(user.Email!)}&token={Uri.EscapeDataString(token)}";
            await emailSender.SendPasswordResetAsync(user.Email!, url, ct);
        }
#pragma warning disable CA1031 // Un fallo de correo no debe revelar si la cuenta existe.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogEmailFailure(ex);
        }
    }

    public async Task<AuthResult<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(NormalizeEmail(request.Email));
        if (user is null)
        {
            return AuthResult<bool>.Failure(AuthError.InvalidToken);
        }

        var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                return AuthResult<bool>.Failure(AuthError.InvalidToken);
            }

            return AuthResult<bool>.ValidationFailure(new Dictionary<string, string[]>
            {
                ["newPassword"] = [.. result.Errors.Select(e => e.Description)],
            });
        }

        await users.ResetAccessFailedCountAsync(user);
        await RevokeAllAsync(user.Id, clock.GetUtcNow(), ct);
        return AuthResult<bool>.Success(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reutilización de refresh token detectada para el usuario {UserId}")]
    private partial void LogTokenReuse(Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo enviar el correo de recuperación")]
    private partial void LogEmailFailure(Exception ex);

    private static string NormalizeEmail(string value) => value.Trim().ToLowerInvariant();

    private static UserDto ToDto(ApplicationUser user) => new(user.Id, user.FullName, user.Email!);

    private async Task<AuthSession> IssueSessionAsync(ApplicationUser user, CancellationToken ct)
    {
        var (session, entity) = BuildSession(user, clock.GetUtcNow());
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return session;
    }

    private (AuthSession Session, RefreshToken Entity) BuildSession(ApplicationUser user, DateTimeOffset now)
    {
        var dto = ToDto(user);
        var access = tokens.CreateAccessToken(dto);
        var refreshValue = tokens.GenerateRefreshToken();
        var expiresAt = now.AddDays(_jwt.RefreshTokenDays);
        var entity = new RefreshToken(user.Id, tokens.HashRefreshToken(refreshValue), now, expiresAt);
        var session = new AuthSession(new AuthResponse(access.Value, access.ExpiresInSeconds, dto), refreshValue, expiresAt);
        return (session, entity);
    }

    private async Task RevokeAllAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var active = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var token in active)
        {
            token.Revoke(now);
        }

        await db.SaveChangesAsync(ct);
    }
}
