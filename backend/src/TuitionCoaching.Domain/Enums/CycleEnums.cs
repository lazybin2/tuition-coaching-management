namespace TuitionCoaching.Domain.Enums;

public enum CycleType
{
    // Cycle ends after N taught days (for example 8, 12 or 16)
    DayCount = 1,

    // Cycle runs from a start date to the same date of the next month
    Monthly = 2
}

public enum CycleStatus
{
    Active = 1,
    Completed = 2
}

public enum DayKind
{
    Taught = 1,
    Makeup = 2,
    StudentAbsent = 3,
    TeacherOff = 4,
    Holiday = 5
}