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

    public (string Token, DateTime ExpiresAt) CreateAccessToken(ApplicationUser user, OrganizationType orgType)
    {
        var expires = DateTime.UtcNow.AddMinutes(_settings.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Role, user.Role.ToString()),
                new Claim("org_id", user.OrganizationId.ToString()),
                new Claim("org_type", orgType.ToString()),
                new Claim("name", user.Name)
            }),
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