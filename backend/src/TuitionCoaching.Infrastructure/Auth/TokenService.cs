using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Auth;

// Registered as singleton: the signing key is built once, not per request.
public class TokenService
{
    private static readonly JsonWebTokenHandler Handler = new();

    private readonly JwtSettings _settings;
    private readonly SigningCredentials _credentials;

    public TokenService(IOptions<JwtSettings> options)
    {
        _settings = options.Value;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.Secret));
        _credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
    }

    // role / organizationId / orgType describe the workspace the person is working in.
    // They are null for personal accounts that have no workspace yet.
    public (string Token, DateTime ExpiresAt) CreateAccessToken(
        ApplicationUser user, string? role, Guid? organizationId, OrganizationType? orgType)
    {
        var expires = DateTime.UtcNow.AddMinutes(_settings.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("name", user.Name),
            new("email", user.Email ?? string.Empty)
        };

        if (user.AccountType is { } accountType) claims.Add(new Claim("acct", accountType.ToString()));
        if (user.IsPlatformAdmin) claims.Add(new Claim("admin", "true"));
        if (role is not null) claims.Add(new Claim(ClaimTypes.Role, role));
        if (organizationId is { } org) claims.Add(new Claim("org_id", org.ToString()));
        if (orgType is { } type) claims.Add(new Claim("org_type", type.ToString()));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _settings.Issuer,
            Audience = _settings.Audience,
            Expires = expires,
            SigningCredentials = _credentials
        };

        return (Handler.CreateToken(descriptor), expires);
    }

    // 64 random bytes, URL-safe
    public static string GenerateRefreshToken()
        => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));

    // SHA-256 hex = 64 characters
    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}