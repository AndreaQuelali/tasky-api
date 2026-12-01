using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Tasky.Application.Auth;
using Tasky.Infrastructure.Auth;

namespace Tasky.Api.Tests;

public sealed class TokenServiceTests
{
    private const string Key = "clave-de-pruebas-con-al-menos-32-bytes-0123456789";
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static TokenService Create(string key = Key) =>
        new(Options.Create(new JwtOptions { SigningKey = key, Issuer = "iss", Audience = "aud" }), new FixedClock(Now));

    private static readonly UserDto User = new(Guid.NewGuid(), "Mateo Vega", "mateo@tasky.test");

    [Fact]
    public async Task Access_token_has_expected_claims_and_expires_in_15_minutes()
    {
        var token = Create().CreateAccessToken(User);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, new TokenValidationParameters
        {
            ValidIssuer = "iss",
            ValidAudience = "aud",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
            ValidateLifetime = false,
        });

        Assert.True(result.IsValid);
        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal(900, token.ExpiresInSeconds);
        Assert.Equal(User.Id.ToString(), jwt.Subject);
        Assert.Equal(User.Email, jwt.GetClaim("email").Value);
        Assert.Equal(User.FullName, jwt.GetClaim("name").Value);
        Assert.False(string.IsNullOrEmpty(jwt.Id));
        Assert.Equal(Now.AddMinutes(15).UtcDateTime, jwt.ValidTo, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Access_token_signed_with_another_key_is_rejected()
    {
        var token = Create("otra-clave-distinta-de-al-menos-32-bytes-9876543210").CreateAccessToken(User);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Value, new TokenValidationParameters
        {
            ValidIssuer = "iss",
            ValidAudience = "aud",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
            ValidateLifetime = false,
        });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Refresh_tokens_are_random_and_hash_is_stable_sha256_hex()
    {
        var service = Create();

        var a = service.GenerateRefreshToken();
        var b = service.GenerateRefreshToken();

        Assert.NotEqual(a, b);
        Assert.Equal(service.HashRefreshToken(a), service.HashRefreshToken(a));
        Assert.Equal(64, service.HashRefreshToken(a).Length);
        Assert.NotEqual(a, service.HashRefreshToken(a));
    }
}
