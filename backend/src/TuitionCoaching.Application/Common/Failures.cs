namespace TuitionCoaching.Application.Common;

// Short helpers for the most common failure results
public static class Failures
{
    public static Result<T> NotFound<T>(string what)
        => Result<T>.Failure("not_found", $"{what} was not found.");

    public static Result<T> Forbidden<T>(string message = "You do not have access to this resource.")
        => Result<T>.Failure("forbidden", message);

    public static Result<T> Conflict<T>(string message)
        => Result<T>.Failure("conflict", message);

    public static Result<T> Validation<T>(string message)
        => Result<T>.Failure("validation", message);
}