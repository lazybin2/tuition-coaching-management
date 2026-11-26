using Google.Apis.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace TuitionCoaching.Infrastructure.Auth;

public record ExternalIdentity(string Subject, string? Email, bool EmailVerified, string? Name);

// Validates ID tokens issued by Google, Microsoft and Apple.
// Signing keys are cached by ConfigurationManager, so no network call per login.
public class ExternalTokenValidator
{
    private static readonly JsonWebTokenHandler Handler = new();

    private static readonly ConfigurationManager<OpenIdConnectConfiguration> MicrosoftConfig = new(
        "https://login.microsoftonline.com/common/v2.0/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = true });

    private static readonly ConfigurationManager<OpenIdConnectConfiguration> AppleConfig = new(
        "https://appleid.apple.com/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = true });

    private readonly ExternalAuthSettings _settings;
    private readonly ILogger<ExternalTokenValidator> _logger;

    public ExternalTokenValidator(IOptions<ExternalAuthSettings> options, ILogger<ExternalTokenValidator> logger)
    {
        _settings = options.Value;
        _logger = logger;
    }

    public async Task<ExternalIdentity?> ValidateAsync(string provider, string idToken, CancellationToken ct)
    {
        try
        {
            return provider switch
            {
                "google" => await ValidateGoogleAsync(idToken),
                "microsoft" => await ValidateOidcAsync(
                    MicrosoftConfig, idToken, _settings.MicrosoftClientIds,
                    iss => iss.StartsWith("https://login.microsoftonline.com/") && iss.EndsWith("/v2.0"),
                    trustEmail: false, // Microsoft email claim is not guaranteed to be verified
                    ct),
                "apple" => await ValidateOidcAsync(
                    AppleConfig, idToken, _settings.AppleClientIds,
                    iss => iss == "https://appleid.apple.com",
                    trustEmail: true,
                    ct),
                _ => null
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "External token validation failed for provider {Provider}", provider);
            return null;
        }
    }

    private async Task<ExternalIdentity?> ValidateGoogleAsync(string idToken)
    {
        var audiences = Clean(_settings.GoogleClientIds);
        if (audiences.Length == 0) return null;

        var payload = await GoogleJsonWebSignature.ValidateAsync(
            idToken, new GoogleJsonWebSignature.ValidationSettings { Audience = audiences });

        return new ExternalIdentity(payload.Subject, payload.Email, payload.EmailVerified, payload.Name);
    }

    private static async Task<ExternalIdentity?> ValidateOidcAsync(
        ConfigurationManager<OpenIdConnectConfiguration> configManager,
        string idToken,
        string[] clientIds,
        Func<string, bool> isIssuerValid,
        bool trustEmail,
        CancellationToken ct)
    {
        var audiences = Clean(clientIds);
        if (audiences.Length == 0) return null;

        var config = await configManager.GetConfigurationAsync(ct);

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            IssuerValidator = (issuer, _, _) => isIssuerValid(issuer)
                ? issuer
                : throw new SecurityTokenInvalidIssuerException("Invalid issuer."),
            ValidateAudience = true,
            ValidAudiences = audiences,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = config.SigningKeys
        };

        var result = await Handler.ValidateTokenAsync(idToken, parameters);
        if (!result.IsValid) return null;

        var claims = result.Claims;
        var subject = GetString(claims, "sub");
        if (string.IsNullOrEmpty(subject)) return null;

        var email = GetString(claims, "email");
        var verified = trustEmail
            && claims.TryGetValue("email_verified", out var v)
            && (v is bool b ? b : bool.TryParse(v?.ToString(), out var parsed) && parsed);

        return new ExternalIdentity(subject, email, verified, GetString(claims, "name"));
    }

    private static string[] Clean(string[] values)
        => values.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();

    private static string? GetString(IDictionary<string, object> claims, string key)
        => claims.TryGetValue(key, out var value) ? value?.ToString() : null;
}