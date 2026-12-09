namespace TuitionCoaching.Domain.Enums;

public enum HolidayKind
{
    // The whole institution is closed (owner only)
    Holiday = 1,

    // The class of one batch is cancelled (owner or the batch teacher)
    ClassCancelled = 2
}