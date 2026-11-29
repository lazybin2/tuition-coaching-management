using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Syllabus;

public interface ISyllabusService
{
    Task<Result<SyllabusProgress>> GetAsync(Guid batchId, CancellationToken ct);
    Task<Result<SyllabusProgress>> AddAsync(Guid batchId, AddSyllabusRequest request, CancellationToken ct);
    Task<Result<SyllabusProgress>> UpdateAsync(Guid topicId, UpdateSyllabusTopicRequest request, CancellationToken ct);
    Task<Result<SyllabusProgress>> SetDoneAsync(Guid topicId, SetDoneRequest request, CancellationToken ct);
    Task<Result<SyllabusProgress>> DeleteAsync(Guid topicId, CancellationToken ct);
}