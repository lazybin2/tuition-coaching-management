using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// A teacher asks a Student or Guardian account to connect to one student record.
// Nothing is visible to the other person until they accept.
public class ConnectionRequest : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;

    public Guid TargetUserId { get; set; }
    public ConnectionKind Kind { get; set; }
    public ConnectionStatus Status { get; set; } = ConnectionStatus.Pending;

    public Guid? RequestedBy { get; set; }
    public DateTime? RespondedAt { get; set; }
}