namespace TuitionCoaching.Infrastructure.Identity;

// Only the SHA-256 hash of the token is stored, never the raw token.
public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    // The workspace this session was opened in, so refreshing keeps the same workspace
    public Guid? OrganizationId { get; set; }

    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedByIp { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
}