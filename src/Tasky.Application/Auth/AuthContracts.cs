namespace Tasky.Application.Auth;

public sealed record RegisterRequest(string FullName, string Email, string Password);

public sealed record LoginRequest(string Email, string Password);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

public sealed record UserDto(Guid Id, string FullName, string Email);

/// <summary>Respuesta pública de login, registro y refresh. El refresh token viaja solo en la cookie.</summary>
public sealed record AuthResponse(string AccessToken, int ExpiresInSeconds, UserDto User);

/// <summary>Resultado interno de una autenticación: la respuesta pública más el refresh token para la cookie.</summary>
public sealed record AuthSession(AuthResponse Response, string RefreshToken, DateTimeOffset RefreshExpiresAt);

public enum AuthError
{
    None,
    EmailTaken,
    InvalidCredentials,
    InvalidToken,
    Validation,
}

/// <summary>Resultado de un caso de uso de autenticación: valor o error (con detalle por campo si aplica).</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "Fábrica de resultados tipada.")]
public sealed class AuthResult<T>
{
    private AuthResult()
    {
    }

    public T? Value { get; private init; }

    public AuthError Error { get; private init; }

    public IReadOnlyDictionary<string, string[]> FieldErrors { get; private init; } = new Dictionary<string, string[]>();

    public bool IsSuccess => Error == AuthError.None;

    public static AuthResult<T> Success(T value) => new() { Value = value };

    public static AuthResult<T> Failure(AuthError error) => new() { Error = error };

    public static AuthResult<T> ValidationFailure(IReadOnlyDictionary<string, string[]> fieldErrors) =>
        new() { Error = AuthError.Validation, FieldErrors = fieldErrors };
}
