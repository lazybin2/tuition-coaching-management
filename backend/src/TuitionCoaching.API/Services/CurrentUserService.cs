using System.Security.Claims;
using TuitionCoaching.Application.Common.Interfaces;

namespace TuitionCoaching.API.Services;

// Reads the logged-in user's data from JWT claims.
// HttpContext is null at design time (migrations), so every property is null-safe.
public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentUserService(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    private ClaimsPrincipal? User => _accessor.HttpContext?.User;

    public Guid? UserId => ParseGuid(User?.FindFirstValue(ClaimTypes.NameIdentifier));

    // "org_id" is the custom claim we will add to the JWT in the next step
    public Guid? OrganizationId => ParseGuid(User?.FindFirstValue("org_id"));

    public string? Role => User?.FindFirstValue(ClaimTypes.Role);

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated ?? false;

    private static Guid? ParseGuid(string? value)
        => Guid.TryParse(value, out var id) ? id : null;
}