using FluentValidation;

namespace TuitionCoaching.Application.Syllabus;

public record SyllabusTopicInput(string Chapter, string Title);
public record AddSyllabusRequest(List<SyllabusTopicInput> Topics);
public record UpdateSyllabusTopicRequest(string Chapter, string Title);

// DoneDate defaults to today when marking a topic as done
public record SetDoneRequest(bool IsDone, DateOnly? DoneDate);

public record SyllabusTopicDto(Guid Id, string Title, bool IsDone, DateOnly? DoneDate);

public record ChapterProgress(string Chapter, int Total, int Done, IReadOnlyList<SyllabusTopicDto> Topics);

public record SyllabusProgress(
    Guid BatchId,
    string BatchName,
    int Total,
    int Done,
    decimal Percent,
    IReadOnlyList<ChapterProgress> Chapters);

public class AddSyllabusRequestValidator : AbstractValidator<AddSyllabusRequest>
{
    public AddSyllabusRequestValidator()
    {
        RuleFor(x => x.Topics).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(t => t.Count <= 100).WithMessage("At most 100 topics can be added at once.");

        RuleForEach(x => x.Topics).ChildRules(t =>
        {
            t.RuleFor(x => x.Chapter).NotEmpty().MaximumLength(200);
            t.RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        });
    }
}

public class UpdateSyllabusTopicRequestValidator : AbstractValidator<UpdateSyllabusTopicRequest>
{
    public UpdateSyllabusTopicRequestValidator()
    {
        RuleFor(x => x.Chapter).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
    }
}