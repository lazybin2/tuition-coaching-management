using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Batches;

// Days example: "Sat,Mon,Wed"
public record BatchRequest(
    string Name,
    string Subject,
    string ClassName,
    Guid? TeacherId,
    string Days,
    TimeOnly StartTime,
    TimeOnly EndTime,
    decimal MonthlyFee);

public record BatchDto(
    Guid Id,
    string Name,
    string Subject,
    string ClassName,
    Guid? TeacherId,
    string? TeacherName,
    string Days,
    TimeOnly StartTime,
    TimeOnly EndTime,
    decimal MonthlyFee,
    bool IsActive,
    int StudentCount);

public class BatchListQuery
{
    public string? Q { get; set; }
    public string? ClassName { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class BatchRequestValidator : AbstractValidator<BatchRequest>
{
    public BatchRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ClassName).NotEmpty().MaximumLength(50);
        RuleFor(x => x.MonthlyFee).GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000);
        RuleFor(x => x.Days)
            .Must(d => DaysHelper.TryNormalize(d, out _))
            .WithMessage("Days must be a comma-separated list of: Sat, Sun, Mon, Tue, Wed, Thu, Fri.");
        RuleFor(x => x.EndTime)
            .GreaterThan(x => x.StartTime)
            .WithMessage("End time must be after start time.");
    }
}