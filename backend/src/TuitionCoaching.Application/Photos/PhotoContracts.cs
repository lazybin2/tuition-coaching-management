using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Photos;

public record PhotoDto(string? PhotoUrl);

public record StoredPhoto(Stream Stream, string ContentType);

public static class PhotoUrls
{
    public const string Prefix = "/api/photos/";

    public static string ToUrl(string fileName) => Prefix + fileName;

    public static string? ToFileName(string? url)
        => url is not null && url.StartsWith(Prefix, StringComparison.Ordinal) ? url[Prefix.Length..] : null;
}

public interface IPhotoStorage
{
    // Returns the stored file name, or null when the file is not a valid image (or is too big)
    Task<string?> SaveAsync(Stream content, CancellationToken ct);

    Task DeleteAsync(string? fileName);

    Task<StoredPhoto?> OpenAsync(string fileName);
}

public interface IPhotoService
{
    Task<Result<PhotoDto>> SetMyPhotoAsync(Stream content, CancellationToken ct);
    Task<Result<PhotoDto>> RemoveMyPhotoAsync(CancellationToken ct);
    Task<Result<PhotoDto>> SetStudentPhotoAsync(Guid studentId, Stream content, CancellationToken ct);
    Task<Result<PhotoDto>> RemoveStudentPhotoAsync(Guid studentId, CancellationToken ct);
}