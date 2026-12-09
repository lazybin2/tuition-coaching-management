using System.Text.Json;
using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Coaching;

// =====================================================================
// Teacher pay setup and payroll
// =====================================================================

// FixedMonthly / PerClass: send Amount. FeePercent: send Percent.
public record TeacherPayRequest(PayMode Mode, decimal Amount, decimal Percent, bool IsActive = true);

public record TeacherPayDto(
    Guid UserId, string Name, string Email, UserRole Role,
    bool HasPay, PayMode? Mode, decimal Amount, decimal Percent, bool IsActive);

public record GeneratePayrollRequest(DateOnly Month);

public record GeneratePayrollResult(
    DateOnly Month, int Created, int Updated, int SkippedFinalized, int PeopleWithoutPay);

public record AdjustSalaryRequest(decimal Adjustment, string? Note);

public record PaySalaryRequest(decimal Amount, PaymentMethod Method, string? Reference, DateOnly? PaidOn, string? Note);

public enum SalaryStatus
{
    Draft = 1,
    Unpaid = 2,
    Partial = 3,
    Paid = 4
}

public record SalaryPaymentDto(Guid Id, decimal Amount, PaymentMethod Method, string? Reference, DateOnly PaidOn, string? Note);

public record SalaryDto(
    Guid Id, Guid UserId, string TeacherName, DateOnly Month,
    PayMode Mode, decimal Rate, decimal Percent, int Classes, decimal FeeBase,
    decimal Calculated, decimal Adjustment, string? AdjustmentNote,
    decimal Net, decimal Paid, decimal Balance, bool IsFinalized, SalaryStatus Status);

public record SalaryDetail(SalaryDto Salary, IReadOnlyList<SalaryPaymentDto> Payments);

public record SalaryMonth(
    DateOnly Month, IReadOnlyList<SalaryDto> Items, decimal TotalNet, decimal TotalPaid, decimal TotalDue);

// =====================================================================
// Expenses and profit / loss
// =====================================================================

public record ExpenseRequest(string Title, ExpenseCategory Category, decimal Amount, DateOnly Date, string? Note);

public record ExpenseDto(Guid Id, string Title, ExpenseCategory Category, decimal Amount, DateOnly Date, string? Note, DateTime CreatedAt);

public class ExpenseListQuery
{
    public DateOnly? Month { get; set; }
    public ExpenseCategory? Category { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public record ExpenseList(IReadOnlyList<ExpenseDto> Items, int Page, int PageSize, int TotalCount, decimal TotalAmount);

public record MethodAmount(PaymentMethod Method, decimal Amount);
public record CategoryAmount(ExpenseCategory Category, decimal Amount);
public record MonthProfit(DateOnly Month, decimal Income, decimal Costs, decimal Profit);

// Cash basis: money that came in and went out inside the month
public record ProfitLossDto(
    DateOnly Month,
    decimal Income,
    IReadOnlyList<MethodAmount> IncomeByMethod,
    decimal Expenses,
    IReadOnlyList<CategoryAmount> ExpensesByCategory,
    decimal SalariesPaid,
    decimal TotalCost,
    decimal NetProfit,
    decimal SalaryStillDue,
    IReadOnlyList<MonthProfit> Trend);

// =====================================================================
// Sibling discount
// =====================================================================

public record CoachingSettingsDto(decimal SiblingDiscountPercent);
public record UpdateCoachingSettingsRequest(decimal SiblingDiscountPercent);

public record FamilyStudentDto(Guid StudentId, string Name, string ClassName, DateOnly AdmissionDate, bool GetsDiscount);
public record FamilyDto(string GuardianPhone, string GuardianName, IReadOnlyList<FamilyStudentDto> Students);

// =====================================================================
// Audit log
// =====================================================================

public record AuditLogDto(
    Guid Id, DateTime CreatedAt, Guid? UserId, string UserName, string? Role,
    AuditAction Action, string EntityType, Guid EntityId, JsonElement Changes);

public class AuditQuery
{
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public Guid? UserId { get; set; }

    // Bangladesh days
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }

    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

// =====================================================================
// Validators
// =====================================================================

internal static class Money
{
    public static bool TwoDecimals(decimal value) => decimal.Round(value, 2) == value;
}

public class TeacherPayRequestValidator : AbstractValidator<TeacherPayRequest>
{
    public TeacherPayRequestValidator()
    {
        RuleFor(x => x.Mode).IsInEnum();

        When(x => x.Mode == PayMode.FixedMonthly, () =>
            RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000)
                .Must(Money.TwoDecimals).WithMessage("Amount can have at most 2 decimal places."));

        When(x => x.Mode == PayMode.PerClass, () =>
            RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(1_000_000)
                .Must(Money.TwoDecimals).WithMessage("Rate can have at most 2 decimal places."));

        When(x => x.Mode == PayMode.FeePercent, () =>
            RuleFor(x => x.Percent).GreaterThan(0).LessThanOrEqualTo(100)
                .Must(Money.TwoDecimals).WithMessage("Percent can have at most 2 decimal places."));
    }
}

public class GeneratePayrollRequestValidator : AbstractValidator<GeneratePayrollRequest>
{
    public GeneratePayrollRequestValidator()
    {
        RuleFor(x => x.Month).Must(m => m != default).WithMessage("Month is required.");
    }
}

public class AdjustSalaryRequestValidator : AbstractValidator<AdjustSalaryRequest>
{
    public AdjustSalaryRequestValidator()
    {
        RuleFor(x => x.Adjustment).InclusiveBetween(-10_000_000, 10_000_000)
            .Must(Money.TwoDecimals).WithMessage("Adjustment can have at most 2 decimal places.");
        RuleFor(x => x.Note).MaximumLength(200);
    }
}

public class PaySalaryRequestValidator : AbstractValidator<PaySalaryRequest>
{
    public PaySalaryRequestValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(10_000_000)
            .Must(Money.TwoDecimals).WithMessage("Amount can have at most 2 decimal places.");

        RuleFor(x => x.Method)
            .Must(m => m is PaymentMethod.Cash or PaymentMethod.Bkash or PaymentMethod.Nagad)
            .WithMessage("Method must be Cash, Bkash or Nagad.");

        RuleFor(x => x.Reference).MaximumLength(100);
        RuleFor(x => x.Reference).NotEmpty()
            .When(x => x.Method is PaymentMethod.Bkash or PaymentMethod.Nagad)
            .WithMessage("Transaction ID is required for bKash and Nagad.");

        RuleFor(x => x.Note).MaximumLength(200);
    }
}

public class ExpenseRequestValidator : AbstractValidator<ExpenseRequest>
{
    public ExpenseRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Category).IsInEnum();
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(100_000_000)
            .Must(Money.TwoDecimals).WithMessage("Amount can have at most 2 decimal places.");
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.Note).MaximumLength(300);
    }
}

public class UpdateCoachingSettingsRequestValidator : AbstractValidator<UpdateCoachingSettingsRequest>
{
    public UpdateCoachingSettingsRequestValidator()
    {
        RuleFor(x => x.SiblingDiscountPercent).InclusiveBetween(0, 100)
            .Must(Money.TwoDecimals).WithMessage("Percent can have at most 2 decimal places.");
    }
}

// =====================================================================
// Services
// =====================================================================

public interface IPayrollService
{
    Task<Result<IReadOnlyList<TeacherPayDto>>> ListTeachersAsync(CancellationToken ct);
    Task<Result<TeacherPayDto>> SetPayAsync(Guid userId, TeacherPayRequest request, CancellationToken ct);

    Task<Result<GeneratePayrollResult>> GenerateAsync(GeneratePayrollRequest request, CancellationToken ct);
    Task<Result<SalaryMonth>> ListAsync(DateOnly? month, CancellationToken ct);
    Task<Result<SalaryDetail>> GetAsync(Guid id, CancellationToken ct);
    Task<Result<SalaryDetail>> AdjustAsync(Guid id, AdjustSalaryRequest request, CancellationToken ct);
    Task<Result<SalaryDetail>> FinalizeAsync(Guid id, CancellationToken ct);
    Task<Result<SalaryDetail>> PayAsync(Guid id, PaySalaryRequest request, CancellationToken ct);

    // A teacher sees only their own finalized salaries
    Task<Result<IReadOnlyList<SalaryDto>>> GetMineAsync(CancellationToken ct);
}

public interface IExpenseService
{
    Task<Result<ExpenseList>> ListAsync(ExpenseListQuery query, CancellationToken ct);
    Task<Result<ExpenseDto>> CreateAsync(ExpenseRequest request, CancellationToken ct);
    Task<Result<ExpenseDto>> UpdateAsync(Guid id, ExpenseRequest request, CancellationToken ct);
    Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct);
}

public interface IProfitLossService
{
    Task<Result<ProfitLossDto>> GetAsync(DateOnly? month, CancellationToken ct);
}

public interface ICoachingSettingsService
{
    Task<Result<CoachingSettingsDto>> GetAsync(CancellationToken ct);
    Task<Result<CoachingSettingsDto>> UpdateAsync(UpdateCoachingSettingsRequest request, CancellationToken ct);

    // Guardians with two or more active children, and which child gets the discount
    Task<Result<IReadOnlyList<FamilyDto>>> ListFamiliesAsync(CancellationToken ct);
}

public interface IAuditService
{
    Task<Result<PagedResult<AuditLogDto>>> ListAsync(AuditQuery query, CancellationToken ct);
    IReadOnlyList<string> EntityTypes();
}