namespace TuitionCoaching.Domain.Common;

public static class SystemTenant
{
    // Platform emails (verification, password reset) belong to no institution.
    // This fixed id keeps them out of every institution's notification history.
    public static readonly Guid Id = new("00000000-0000-0000-0000-00000000f001");
}