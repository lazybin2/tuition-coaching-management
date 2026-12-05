using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Photos;

namespace TuitionCoaching.Infrastructure.Services;

public class UploadSettings
{
    public const string SectionName = "Uploads";

    // Empty = a "TuitionCoaching/photos" folder inside the user's local app data.
    // In production set a full path (or replace this class with cloud storage).
    public string PhotoFolder { get; set; } = string.Empty;
}

// Stores photos on disk under random, unguessable names.
// The file type is decided by the real file bytes, never by the name the user sent.
public class LocalPhotoStorage : IPhotoStorage
{
    private const int MaxBytes = 2 * 1024 * 1024;

    private static readonly Regex SafeName = new(@"^[a-f0-9]{48}\.(jpg|png|webp)$", RegexOptions.Compiled);

    private readonly string _root;

    public LocalPhotoStorage(IOptions<UploadSettings> options)
    {
        var folder = options.Value.PhotoFolder;

        _root = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TuitionCoaching", "photos")
            : Path.GetFullPath(folder);

        Directory.CreateDirectory(_root);
    }

    public async Task<string?> SaveAsync(Stream content, CancellationToken ct)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;

        while ((read = await content.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + read > MaxBytes) return null;
            memory.Write(buffer, 0, read);
        }

        var bytes = memory.ToArray();
        var extension = DetectExtension(bytes);
        if (extension is null) return null;

        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant() + extension;
        await File.WriteAllBytesAsync(Path.Combine(_root, name), bytes, ct);
        return name;
    }

    public Task DeleteAsync(string? fileName)
    {
        if (fileName is not null && SafeName.IsMatch(fileName))
        {
            try { File.Delete(Path.Combine(_root, fileName)); }
            catch (IOException) { /* an orphan file is harmless */ }
        }

        return Task.CompletedTask;
    }

    public Task<StoredPhoto?> OpenAsync(string fileName)
    {
        // The strict name pattern also blocks path tricks like "../"
        if (!SafeName.IsMatch(fileName)) return Task.FromResult<StoredPhoto?>(null);

        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path)) return Task.FromResult<StoredPhoto?>(null);

        var contentType = fileName.EndsWith(".png", StringComparison.Ordinal) ? "image/png"
            : fileName.EndsWith(".webp", StringComparison.Ordinal) ? "image/webp"
            : "image/jpeg";

        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        return Task.FromResult<StoredPhoto?>(new StoredPhoto(stream, contentType));
    }

    private static string? DetectExtension(byte[] b)
    {
        // JPEG
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";

        // PNG
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47
            && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A) return ".png";

        // WebP: "RIFF" .... "WEBP"
        if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46
            && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";

        return null;
    }
}