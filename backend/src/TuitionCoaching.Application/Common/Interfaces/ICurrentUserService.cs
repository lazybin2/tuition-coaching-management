namespace TuitionCoaching.Application.Common.Interfaces;

// Gives access to the logged-in user's identity.
// Implemented in the API project because it needs HttpContext.
public interface ICurrentUserService
{
    Guid? UserId { get; }
    Guid? OrganizationId { get; }
    string? Role { get; }
    bool IsAuthenticated { get; }
}