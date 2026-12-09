using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// How one teacher (or the owner who teaches) is paid. One row per person per workspace.
public class TeacherPay : TenantEntity
{
    public Guid UserId { get; set; }
    public PayMode Mode { get; set; }

    // FixedMonthly: the monthly salary. PerClass: the rate of one class.
    public decimal Amount { get; set; }

    // FeePercent only
    public decimal Percent { get; set; }

    public bool IsActive { get; set; } = true;
}

// The salary of one person for one month
public class SalaryRecord : TenantEntity
{
    public Guid UserId { get; set; }

    // First day of the month
    public DateOnly Month { get; set; }

    // A copy of the pay setup at the time of calculation
    public PayMode Mode { get; set; }
    public decimal Rate { get; set; }
    public decimal Percent { get; set; }

    // The numbers the salary was calculated from (stored for every mode, for information)
    public int Classes { get; set; }
    public decimal FeeBase { get; set; }

    public decimal Calculated { get; set; }

    // Bonus (plus) or deduction (minus)
    public decimal Adjustment { get; set; }
    public string? AdjustmentNote { get; set; }

    public bool IsFinalized { get; set; }
    public DateTime? FinalizedAt { get; set; }

    public ICollection<SalaryPayment> Payments { get; set; } = new List<SalaryPayment>();
}

public class SalaryPayment : TenantEntity
{
    public Guid SalaryRecordId { get; set; }
    public SalaryRecord SalaryRecord { get; set; } = null!;

    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
    public string? Reference { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
    public Guid? PaidBy { get; set; }
}