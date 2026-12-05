using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Photos;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
public class PhotosController : ApiControllerBase
{
    private const long MaxBytes = 2 * 1024 * 1024;

    private readonly IPhotoService _photos;
    private readonly IPhotoStorage _storage;

    public PhotosController(IPhotoService photos, IPhotoStorage storage)
    {
        _photos = photos;
        _storage = storage;
    }

    // ---------- My own photo (any logged-in user) ----------

    [HttpPost("me/photo")]
    [Authorize]
    [RequestSizeLimit(3_000_000)]
    public async Task<IActionResult> SetMine(IFormFile file, CancellationToken ct)
    {
        if (Invalid(file)) return ToResult(BadFile());

        await using var stream = file.OpenReadStream();
        return ToResult(await _photos.SetMyPhotoAsync(stream, ct));
    }

    [HttpDelete("me/photo")]
    [Authorize]
    public async Task<IActionResult> RemoveMine(CancellationToken ct)
        => ToResult(await _photos.RemoveMyPhotoAsync(ct));

    // ---------- A student's photo (Owner and Staff) ----------

    [HttpPost("students/{id:guid}/photo")]
    [Authorize(Policy = Policies.StudentWrite)]
    [RequestSizeLimit(3_000_000)]
    public async Task<IActionResult> SetStudent(Guid id, IFormFile file, CancellationToken ct)
    {
        if (Invalid(file)) return ToResult(BadFile());

        await using var stream = file.OpenReadStream();
        return ToResult(await _photos.SetStudentPhotoAsync(id, stream, ct));
    }

    [HttpDelete("students/{id:guid}/photo")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> RemoveStudent(Guid id, CancellationToken ct)
        => ToResult(await _photos.RemoveStudentPhotoAsync(id, ct));

    // ---------- Serving ----------

    // Public on purpose: an <img> tag cannot send a login token.
    // Names are 48 random hex characters, so a photo cannot be guessed.
    [HttpGet("photos/{fileName}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(string fileName)
    {
        var photo = await _storage.OpenAsync(fileName);
        if (photo is null) return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=86400";
        return File(photo.Stream, photo.ContentType);
    }

    private static bool Invalid(IFormFile? file) => file is null || file.Length is 0 or > MaxBytes;

    private static Result<PhotoDto> BadFile()
        => Failures.Validation<PhotoDto>("Photo must be a JPEG, PNG or WebP image of at most 2 MB.");
}