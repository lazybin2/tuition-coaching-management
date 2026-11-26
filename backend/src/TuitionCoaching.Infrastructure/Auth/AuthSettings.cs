namespace TuitionCoaching.Infrastructure.Auth;

public class JwtSettings
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string Secret { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 30;
}

public class ExternalAuthSettings
{
    public const string SectionName = "ExternalAuth";

    // Client IDs from Google Cloud, Microsoft Entra and Apple Developer consoles
    public string[] GoogleClientIds { get; set; } = [];
    public string[] MicrosoftClientIds { get; set; } = [];
    public string[] AppleClientIds { get; set; } = [];
}