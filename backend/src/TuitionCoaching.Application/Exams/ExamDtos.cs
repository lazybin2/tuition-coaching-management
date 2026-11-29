using FluentValidation;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Exams;

public record ExamTopicRequest(string Name, decimal MaxMarks);

// Topics are optional. When given, their MaxMarks must add up to TotalMarks.
public record CreateExamRequest(string Title, DateOnly Date, decimal TotalMarks, List<ExamTopicRequest>? Topics);

public record ExamTopicDto(Guid Id, string Name, decimal MaxMarks);

public record ExamDto(
    Guid Id,
    Guid BatchId,
    string BatchName,
    string Title,
    DateOnly Date,
    decimal TotalMarks,
    IReadOnlyList<ExamTopicDto> Topics,
    int ResultCount);

public class ExamListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public record TopicMarkEntry(Guid TopicId, decimal Marks);

// Exam without topics: send Marks. Exam with topics: send TopicMarks for EVERY topic.
public record ResultEntry(Guid StudentId, decimal? Marks, List<TopicMarkEntry>? TopicMarks);

public record EnterResultsRequest(List<ResultEntry> Results);

public record TopicMarkDto(Guid TopicId, decimal Marks);

public record MeritRow(
    int Rank,
    Guid StudentId,
    string StudentName,
    decimal Marks,
    decimal Percent,
    IReadOnlyList<TopicMarkDto> TopicMarks);

public record MeritList(
    Guid ExamId,
    string Title,
    DateOnly Date,
    string BatchName,
    decimal TotalMarks,
    IReadOnlyList<ExamTopicDto> Topics,
    IReadOnlyList<MeritRow> Rows);

public record ExamScore(
    Guid ExamId,
    string Title,
    DateOnly Date,
    string BatchName,
    decimal Marks,
    decimal TotalMarks,
    decimal Percent,
    int Rank,
    int Participants);

public record WeakTopic(string BatchName, string Topic, decimal Obtained, decimal Max, decimal Percent);

public record StudentExamProgress(
    Guid StudentId,
    string StudentName,
    decimal AveragePercent,
    IReadOnlyList<ExamScore> Scores,
    IReadOnlyList<WeakTopic> WeakTopics);

public class CreateExamRequestValidator : AbstractValidator<CreateExamRequest>
{
    public CreateExamRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.TotalMarks)
            .GreaterThan(0).LessThanOrEqualTo(1000)
            .Must(m => decimal.Round(m, 2) == m).WithMessage("Marks can have at most 2 decimal places.");

        When(x => x.Topics is { Count: > 0 }, () =>
        {
            RuleFor(x => x.Topics!).Must(t => t.Count <= 30).WithMessage("At most 30 topics are allowed.");

            RuleForEach(x => x.Topics!).ChildRules(t =>
            {
                t.RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
                t.RuleFor(x => x.MaxMarks).GreaterThan(0)
                    .Must(m => decimal.Round(m, 2) == m).WithMessage("Marks can have at most 2 decimal places.");
            });

            RuleFor(x => x.Topics!)
                .Must(t => t.Select(x => (x.Name ?? string.Empty).Trim().ToLowerInvariant()).Distinct().Count() == t.Count)
                .WithMessage("Topic names must be different.");

            RuleFor(x => x)
                .Must(x => x.Topics!.Sum(t => t.MaxMarks) == x.TotalMarks)
                .WithMessage("Topic marks must add up to the total marks.");
        });
    }
}

public class EnterResultsRequestValidator : AbstractValidator<EnterResultsRequest>
{
    public EnterResultsRequestValidator()
    {
        RuleFor(x => x.Results).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(r => r.Count <= 500).WithMessage("Between 1 and 500 results are allowed per request.")
            .Must(r => r.Select(x => x.StudentId).Distinct().Count() == r.Count)
            .WithMessage("A student cannot appear twice in one request.");

        RuleForEach(x => x.Results).ChildRules(r =>
        {
            r.RuleFor(x => x.StudentId).NotEmpty();
            r.RuleFor(x => x.Marks).GreaterThanOrEqualTo(0).When(x => x.Marks.HasValue);
            r.RuleFor(x => x.TopicMarks)
                .Must(t => t!.Count <= 30).When(x => x.TopicMarks is not null);
        });
    }
}