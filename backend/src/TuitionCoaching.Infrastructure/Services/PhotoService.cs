using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Photos;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class PhotoService : IPhotoService
{
    private const string BadImage = "Photo must be a JPEG, PNG or WebP image of at most 2 MB.";

    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IPhotoStorage _storage;

    public PhotoService(
        UserManager<ApplicationUser> users, AppDbContext db, ICurrentUserService currentUser, IPhotoStorage storage)
    {
        _users = users;
        _db = db;
        _currentUser = currentUser;
        _storage = storage;
    }

    // ---------- My own photo ----------

    public async Task<Result<PhotoDto>> SetMyPhotoAsync(Stream content, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user is null) return Failures.Forbidden<PhotoDto>();

        var name = await _storage.SaveAsync(content, ct);
        if (name is null) return Failures.Validation<PhotoDto>(BadImage);

        var old = user.PhotoUrl;
        user.PhotoUrl = PhotoUrls.ToUrl(name);

        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
        {
            await _storage.DeleteAsync(name);
            return Failures.Validation<PhotoDto>(string.Join(" ", update.Errors.Select(e => e.Description)));
        }

        await _storage.DeleteAsync(PhotoUrls.ToFileName(old));
        return Result<PhotoDto>.Success(new PhotoDto(user.PhotoUrl));
    }

    public async Task<Result<PhotoDto>> RemoveMyPhotoAsync(CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user is null) return Failures.Forbidden<PhotoDto>();

        var old = user.PhotoUrl;
        user.PhotoUrl = null;

        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
            return Failures.Validation<PhotoDto>(string.Join(" ", update.Errors.Select(e => e.Description)));

        await _storage.DeleteAsync(PhotoUrls.ToFileName(old));
        return Result<PhotoDto>.Success(new PhotoDto(null));
    }

    // ---------- A student's photo (set by the Owner or Staff) ----------

    public async Task<Result<PhotoDto>> SetStudentPhotoAsync(Guid studentId, Stream content, CancellationToken ct)
    {
        // Tenant filter is automatic: another institution's student is "not found"
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Failures.NotFound<PhotoDto>("Student");

        var name = await _storage.SaveAsync(content, ct);
        if (name is null) return Failures.Validation<PhotoDto>(BadImage);

        var old = student.PhotoUrl;
        student.PhotoUrl = PhotoUrls.ToUrl(name);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await _storage.DeleteAsync(name);
            throw;
        }

        await _storage.DeleteAsync(PhotoUrls.ToFileName(old));
        return Result<PhotoDto>.Success(new PhotoDto(student.PhotoUrl));
    }

    public async Task<Result<PhotoDto>> RemoveStudentPhotoAsync(Guid studentId, CancellationToken ct)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Failures.NotFound<PhotoDto>("Student");

        var old = student.PhotoUrl;
        student.PhotoUrl = null;
        await _db.SaveChangesAsync(ct);

        await _storage.DeleteAsync(PhotoUrls.ToFileName(old));
        return Result<PhotoDto>.Success(new PhotoDto(null));
    }

    private async Task<ApplicationUser?> CurrentAsync()
    {
        if (_currentUser.UserId is not { } id) return null;

        var user = await _users.FindByIdAsync(id.ToString());
        return user is { IsActive: true } ? user : null;
    }
}