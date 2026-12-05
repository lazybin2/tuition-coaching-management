using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Exams;

public interface IExamService
{
    Task<Result<PagedResult<ExamDto>>> ListByBatchAsync(Guid batchId, ExamListQuery query, CancellationToken ct);
    Task<Result<ExamDto>> CreateAsync(Guid batchId, CreateExamRequest request, CancellationToken ct);

    // Merit list (rank 1 = highest marks, equal marks share the same rank)
    Task<Result<MeritList>> GetResultsAsync(Guid examId, CancellationToken ct);
    Task<Result<MeritList>> EnterResultsAsync(Guid examId, EnterResultsRequest request, CancellationToken ct);

    Task<Result<StudentExamProgress>> GetStudentProgressAsync(Guid studentId, CancellationToken ct);
    Task<Result<StudentExamProgress>> GetMyProgressAsync(Guid studentId, CancellationToken ct);
    Task<Result<StudentExamProgress>> GetChildProgressAsync(Guid studentId, CancellationToken ct);
}