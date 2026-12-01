using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Tasky.Application.Auth;

namespace Tasky.Api.Endpoints;

public static class AuthEndpoints
{
    public const string RefreshCookieName = "tasky_refresh";
    public const string AuthRateLimitPolicy = "auth";
    public const string RefreshRateLimitPolicy = "refresh";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/register", RegisterAsync)
            .WithName("register")
            .WithValidation<RegisterRequest>()
            .RequireRateLimiting(AuthRateLimitPolicy)
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/login", LoginAsync)
            .WithName("login")
            .WithValidation<LoginRequest>()
            .RequireRateLimiting(AuthRateLimitPolicy)
            .Produces<AuthResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/refresh", RefreshAsync)
            .WithName("refresh")
            .RequireRateLimiting(RefreshRateLimitPolicy)
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/logout", LogoutAsync)
            .WithName("logout")
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/me", GetCurrentUserAsync)
            .WithName("getCurrentUser")
            .RequireAuthorization()
            .Produces<UserDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/forgot-password", ForgotPasswordAsync)
            .WithName("forgotPassword")
            .WithValidation<ForgotPasswordRequest>()
            .RequireRateLimiting(AuthRateLimitPolicy)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/reset-password", ResetPasswordAsync)
            .WithName("resetPassword")
            .WithValidation<ResetPasswordRequest>()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request, IAuthService auth, HttpContext http, CancellationToken ct)
    {
        var result = await auth.RegisterAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.Error switch
            {
                AuthError.EmailTaken => Results.Problem(
                    title: "El correo ya está registrado.", statusCode: StatusCodes.Status409Conflict),
                _ => Results.ValidationProblem(result.FieldErrors.ToDictionary(p => p.Key, p => p.Value)),
            };
        }

        SetRefreshCookie(http, result.Value!);
        return Results.Created("/api/auth/me", result.Value!.Response);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, IAuthService auth, HttpContext http, CancellationToken ct)
    {
        var result = await auth.LoginAsync(request, ct);
        if (!result.IsSuccess)
        {
            return InvalidCredentials();
        }

        SetRefreshCookie(http, result.Value!);
        return Results.Ok(result.Value!.Response);
    }

    private static async Task<IResult> RefreshAsync(IAuthService auth, HttpContext http, CancellationToken ct)
    {
        var result = await auth.RefreshAsync(http.Request.Cookies[RefreshCookieName], ct);
        if (!result.IsSuccess)
        {
            ClearRefreshCookie(http);
            return Results.Problem(
                title: "La sesión no es válida o expiró.", statusCode: StatusCodes.Status401Unauthorized);
        }

        SetRefreshCookie(http, result.Value!);
        return Results.Ok(result.Value!.Response);
    }

    private static async Task<IResult> LogoutAsync(IAuthService auth, HttpContext http, CancellationToken ct)
    {
        await auth.LogoutAsync(http.Request.Cookies[RefreshCookieName], ct);
        ClearRefreshCookie(http);
        return Results.NoContent();
    }

    private static async Task<IResult> GetCurrentUserAsync(ClaimsPrincipal principal, IAuthService auth, CancellationToken ct)
    {
        var sub = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        if (!Guid.TryParse(sub, out var userId))
        {
            return Results.Unauthorized();
        }

        var user = await auth.GetUserAsync(userId, ct);
        return user is null ? Results.Unauthorized() : Results.Ok(user);
    }

    private static async Task<IResult> ForgotPasswordAsync(ForgotPasswordRequest request, IAuthService auth, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request.Email, ct);
        return Results.Accepted();
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest request, IAuthService auth, CancellationToken ct)
    {
        var result = await auth.ResetPasswordAsync(request, ct);
        if (result.IsSuccess)
        {
            return Results.NoContent();
        }

        return result.Error == AuthError.Validation
            ? Results.ValidationProblem(result.FieldErrors.ToDictionary(p => p.Key, p => p.Value))
            : Results.Problem(
                title: "El enlace no es válido o expiró.", statusCode: StatusCodes.Status400BadRequest);
    }

    private static IResult InvalidCredentials() => Results.Problem(
        title: "Correo o contraseña incorrectos.", statusCode: StatusCodes.Status401Unauthorized);

    private static void SetRefreshCookie(HttpContext http, AuthSession session) =>
        http.Response.Cookies.Append(RefreshCookieName, session.RefreshToken, CookieOptions(session.RefreshExpiresAt));

    private static void ClearRefreshCookie(HttpContext http) =>
        http.Response.Cookies.Delete(RefreshCookieName, CookieOptions(null));

    private static CookieOptions CookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/api/auth",
        Expires = expires,
    };
}
