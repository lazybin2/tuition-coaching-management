using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// The fee plan of one student in one batch (one plan per enrollment)
public class StudentPlan : TenantEntity
{
    public Guid EnrollmentId { get; set; }
    public Enrollment Enrollment { get; set; } = null!;

    public CycleType Type { get; set; }

    // DayCount only: how many counted days make one cycle
    public int? DaysPerCycle { get; set; }

    // Monthly only: for example "Sat,Mon,Wed"
    public string? WeekDays { get; set; }

    // Monthly only: the date the first cycle starts
    public DateOnly? StartDate { get; set; }

    // When true, a day the student skipped still counts as a taught day
    public bool CountStudentAbsent { get; set; }

    // Fee of one cycle (used by Step 17 when a cycle ends)
    public decimal CycleFee { get; set; }

    public bool IsActive { get; set; } = true;
}

public class TuitionCycle : TenantEntity
{
    public Guid PlanId { get; set; }
    public StudentPlan Plan { get; set; } = null!;

    public int Number { get; set; }
    public DateOnly StartDate { get; set; }

    // Monthly: planned end date. DayCount: set when the cycle completes.
    public DateOnly? EndDate { get; set; }

    // DayCount only: the target is copied when the cycle starts, so later plan edits do not change it
    public int? TargetDays { get; set; }

    public CycleStatus Status { get; set; } = CycleStatus.Active;
    public DateTime? CompletedAt { get; set; }
    // Set when the fee and the messages of this cycle were handled. Null = not billed yet.
    public DateTime? SettledAt { get; set; }
}

public class CycleDay : TenantEntity
{
    public Guid CycleId { get; set; }
    public TuitionCycle Cycle { get; set; } = null!;

    public Guid PlanId { get; set; }

    public DateOnly Date { get; set; }
    public DayKind Kind { get; set; }

    // Stored at write time, so changing the plan later never rewrites history
    public bool IsCounted { get; set; }

    public string? Note { get; set; }

    // Makeup only: the TeacherOff day this class replaces
    public Guid? MakeupForDayId { get; set; }
}