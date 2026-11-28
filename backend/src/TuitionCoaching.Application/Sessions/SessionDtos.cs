using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Sessions;

public record SessionRequest(DateOnly Date, string Topic, string? Homework, string? Note);

public record SessionDto(
    Guid Id,
    Guid BatchId,
    string BatchName,
    DateOnly Date,
    string Topic,
    string? Homework,
    string? Note,
    Guid? TakenBy,
    int PresentCount,
    int AbsentCount,
    int LateCount);

public class SessionListQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public class SessionRequestValidator : AbstractValidator<SessionRequest>
{
    public SessionRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.Topic).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Homework).MaximumLength(1000);
        RuleFor(x => x.Note).MaximumLength(1000);
    }
}