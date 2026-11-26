namespace TuitionCoaching.Application.Common;

// Simple result type so services do not throw exceptions for expected failures
public sealed class Result<T>
{
    private Result() { }

    public bool Succeeded { get; private init; }
    public T? Value { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static Result<T> Success(T value) => new() { Succeeded = true, Value = value };

    public static Result<T> Failure(string code, string message)
        => new() { ErrorCode = code, ErrorMessage = message };
}