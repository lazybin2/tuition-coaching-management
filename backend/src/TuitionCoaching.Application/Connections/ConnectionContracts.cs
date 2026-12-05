using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Connections;

public record ConnectionRequestInput(string Email, ConnectionKind Kind);

// Search shows the minimum only: name and picture. Never the email or phone.
public record ConnectionSearchResult(Guid UserId, string Name, string? PhotoUrl, ConnectionKind Kind);

// Teacher side: everyone connected (or asked) for one student
public record ConnectionDto(
    Guid Id,
    ConnectionKind Kind,
    ConnectionStatus Status,
    Guid StudentId,
    string StudentName,
    Guid TargetUserId,
    string TargetName,
    string? TargetPhotoUrl,
    DateTime CreatedAt,
    DateTime? RespondedAt);

// Student / Guardian side: requests waiting for them, and connections they already accepted
public record MyConnectionDto(
    Guid Id,
    ConnectionKind Kind,
    ConnectionStatus Status,
    Guid StudentId,
    string StudentName,
    string Institution,
    DateTime CreatedAt);

public class ConnectionRequestInputValidator : AbstractValidator<ConnectionRequestInput>
{
    public ConnectionRequestInputValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Kind).IsInEnum();
    }
}

public interface IConnectionService
{
    // ----- Teacher / Owner / Staff -----
    Task<Result<ConnectionSearchResult>> SearchAsync(string email, ConnectionKind kind, CancellationToken ct);
    Task<Result<ConnectionDto>> RequestAsync(Guid studentId, ConnectionRequestInput request, CancellationToken ct);
    Task<Result<IReadOnlyList<ConnectionDto>>> ListForStudentAsync(Guid studentId, CancellationToken ct);
    Task<Result<bool>> RevokeAsync(Guid connectionId, CancellationToken ct);

    // ----- Student / Guardian -----
    Task<Result<IReadOnlyList<MyConnectionDto>>> ListMineAsync(CancellationToken ct);
    Task<Result<bool>> AcceptAsync(Guid connectionId, CancellationToken ct);
    Task<Result<bool>> DeclineAsync(Guid connectionId, CancellationToken ct);
    Task<Result<bool>> LeaveAsync(Guid connectionId, CancellationToken ct);
}