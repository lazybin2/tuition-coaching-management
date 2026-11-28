namespace TuitionCoaching.Application.Dashboard;

public record MonthlyIncome(DateOnly Month, decimal Amount);

public record DueItem(
    Guid FeeId,
    Guid StudentId,
    string StudentName,
    string GuardianPhone,
    string BatchName,
    DateOnly Month,
    DateOnly DueDate,
    decimal Balance,
    int DaysOverdue);

public record TodayClass(
    Guid BatchId,
    string BatchName,
    string? TeacherName,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int StudentCount,
    bool SessionLogged);

// Students who have 2 or more overdue unpaid monthly fees
public record LongDueAlert(
    Guid StudentId,
    string StudentName,
    string GuardianPhone,
    int MonthsDue,
    decimal TotalDue);

public record DashboardDto(
    DateOnly Today,
    DateOnly Month,
    decimal IncomeThisMonth,
    decimal BilledThisMonth,
    decimal CollectedForThisMonth,
    decimal CollectionRate,
    decimal TotalDue,
    int ActiveStudents,
    int ActiveBatches,
    IReadOnlyList<MonthlyIncome> IncomeChart,
    IReadOnlyList<DueItem> TopDues,
    IReadOnlyList<TodayClass> TodayClasses,
    IReadOnlyList<LongDueAlert> LongDueAlerts);