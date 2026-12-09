namespace TuitionCoaching.Domain.Enums;

public enum PayMode
{
    // A fixed salary every month
    FixedMonthly = 1,

    // Rate x number of classes the teacher logged in the month
    PerClass = 2,

    // Percentage of the fees collected in the month from the teacher's batches
    FeePercent = 3
}

public enum ExpenseCategory
{
    Rent = 1,
    Utilities = 2,
    Supplies = 3,
    Marketing = 4,
    Maintenance = 5,
    Other = 6
}

public enum AuditAction
{
    Created = 1,
    Updated = 2,
    Deleted = 3
}