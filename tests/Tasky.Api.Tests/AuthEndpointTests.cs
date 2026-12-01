using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Tasky.Application.Auth;
using Tasky.Infrastructure.Persistence;

namespace Tasky.Api.Tests;

[Collection(ApiTestGroup.Name)]
public sealed class AuthEndpointTests(TaskyApiFactory factory)
{
    private const string Password = "Secreta123";
    private static CancellationToken Ct => CancellationToken.None;

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@tasky.test";

    private static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");

    private static string? RefreshCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return null;
        }

        var header = values.FirstOrDefault(v => v.StartsWith("tasky_refresh=", StringComparison.Ordinal));
        return header?.Split(';')[0]["tasky_refresh=".Length..];
    }

    private async Task<(HttpResponseMessage Response, string Email)> RegisterAsync(string? email = null)
    {
        email ??= NewEmail();
        using var client = factory.CreateClient();
        var response = await client.PostAsync(
            "/api/auth/register", Json(new { fullName = "Mateo Vega", email, password = Password }), Ct);
        return (response, email);
    }

    private async Task<HttpResponseMessage> PostWithCookieAsync(string path, string? cookie)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", $"tasky_refresh={cookie}");
        }

        return await client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Register_valid_returns_201_cookie_and_me_returns_user()
    {
        var (response, email) = await RegisterAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(RefreshCookie(response));
        var setCookie = string.Join(';', response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", setCookie, StringComparison.OrdinalIgnoreCase);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(Ct);
        Assert.NotNull(auth);
        Assert.Equal(900, auth.ExpiresInSeconds);

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var me = await client.GetFromJsonAsync<UserDto>("/api/auth/me", Ct);
        Assert.Equal(email, me!.Email);
        Assert.Equal("Mateo Vega", me.FullName);
    }

    [Fact]
    public async Task Register_duplicate_email_ignoring_case_returns_409()
    {
        var (_, email) = await RegisterAsync();

        var (second, _) = await RegisterAsync(email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Register_invalid_data_returns_400_with_field_errors()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsync(
            "/api/auth/register", Json(new { fullName = "", email = "no-es-correo", password = "corta" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var errors = doc.RootElement.GetProperty("errors");
        Assert.True(errors.TryGetProperty("fullName", out _));
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Login_correct_returns_200_and_wrong_password_returns_generic_401()
    {
        var (_, email) = await RegisterAsync();
        using var client = factory.CreateClient();

        var ok = await client.PostAsync("/api/auth/login", Json(new { email, password = Password }), Ct);
        var wrong = await client.PostAsync("/api/auth/login", Json(new { email, password = "Incorrecta1" }), Ct);
        var unknown = await client.PostAsync("/api/auth/login", Json(new { email = NewEmail(), password = Password }), Ct);

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.NotNull(RefreshCookie(ok));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(
            await wrong.Content.ReadAsStringAsync(Ct) is var a ? Strip(a) : "",
            Strip(await unknown.Content.ReadAsStringAsync(Ct)));
    }

    // Quita los campos variables (traceId) para comparar mensajes de error.
    private static string Strip(string problem)
    {
        using var doc = JsonDocument.Parse(problem);
        return doc.RootElement.GetProperty("title").GetString() ?? "";
    }

    [Fact]
    public async Task Login_locks_account_after_five_failures()
    {
        var (_, email) = await RegisterAsync();
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            var failed = await client.PostAsync("/api/auth/login", Json(new { email, password = "Incorrecta1" }), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        var locked = await client.PostAsync("/api/auth/login", Json(new { email, password = Password }), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
    }

    [Fact]
    public async Task Me_without_token_returns_401()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_token_and_reuse_revokes_every_session()
    {
        var (register, email) = await RegisterAsync();
        var first = RefreshCookie(register)!;

        var rotated = await PostWithCookieAsync("/api/auth/refresh", first);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = RefreshCookie(rotated)!;
        Assert.NotEqual(first, second);

        var reuse = await PostWithCookieAsync("/api/auth/refresh", first);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        var afterReuse = await PostWithCookieAsync("/api/auth/refresh", second);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskyDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(Ct);
        Assert.DoesNotContain(await db.RefreshTokens.Where(t => t.UserId == userId).ToListAsync(Ct), t => !t.IsRevoked);
    }

    [Fact]
    public async Task Refresh_without_cookie_returns_401()
    {
        var response = await PostWithCookieAsync("/api/auth/refresh", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_token_and_later_refresh_returns_401()
    {
        var (register, _) = await RegisterAsync();
        var cookie = RefreshCookie(register)!;

        var logout = await PostWithCookieAsync("/api/auth/logout", cookie);
        var again = await PostWithCookieAsync("/api/auth/logout", cookie);
        var refresh = await PostWithCookieAsync("/api/auth/refresh", cookie);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Forgot_password_returns_202_for_known_and_unknown_but_only_sends_for_known()
    {
        var (_, email) = await RegisterAsync();
        var unknown = NewEmail();
        using var client = factory.CreateClient();

        var known = await client.PostAsync("/api/auth/forgot-password", Json(new { email }), Ct);
        var missing = await client.PostAsync("/api/auth/forgot-password", Json(new { email = unknown }), Ct);

        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, missing.StatusCode);
        Assert.Contains(factory.Emails.Sent, m => m.Email == email && m.Url.Contains("/reset-password?email=", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Emails.Sent, m => m.Email == unknown);
    }

    [Fact]
    public async Task Reset_password_with_valid_token_changes_password_and_invalid_token_returns_400()
    {
        var (register, email) = await RegisterAsync();
        var oldCookie = RefreshCookie(register)!;
        using var client = factory.CreateClient();
        await client.PostAsync("/api/auth/forgot-password", Json(new { email }), Ct);
        var url = factory.Emails.Sent.Last(m => m.Email == email).Url;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("token=", StringComparison.Ordinal) + 6)..]);

        var invalid = await client.PostAsync(
            "/api/auth/reset-password", Json(new { email, token = "token-invalido", newPassword = "NuevaClave456" }), Ct);
        var reset = await client.PostAsync(
            "/api/auth/reset-password", Json(new { email, token, newPassword = "NuevaClave456" }), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        var oldLogin = await client.PostAsync("/api/auth/login", Json(new { email, password = Password }), Ct);
        var newLogin = await client.PostAsync("/api/auth/login", Json(new { email, password = "NuevaClave456" }), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);

        var staleSession = await PostWithCookieAsync("/api/auth/refresh", oldCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, staleSession.StatusCode);
    }

    [Fact]
    public async Task OpenApi_exposes_operation_ids_and_bearer_scheme()
    {
        using var devFactory = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        // En Development la API migra sola; la base de pruebas ya está migrada.
        using var client = devFactory.CreateClient();

        var json = await client.GetStringAsync("/openapi/v1.json", Ct);

        foreach (var id in new[] { "register", "login", "refresh", "logout", "getCurrentUser", "forgotPassword", "resetPassword" })
        {
            Assert.Contains($"\"operationId\": \"{id}\"", json, StringComparison.Ordinal);
        }

        Assert.Contains("\"bearer\"", json, StringComparison.Ordinal);
    }
}
