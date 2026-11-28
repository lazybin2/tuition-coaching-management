using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Accounts;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Auth;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class StudentAccountService : IStudentAccountService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public StudentAccountService(UserManager<ApplicationUser> users, AppDbContext db, ICurrentUserService currentUser)
    {
        _users = users;
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<CreateLoginsResult>> CreateLoginsAsync(
        Guid studentId, CreateLoginsRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<CreateLoginsResult>();

        // Tenant filter is automatic: another institution's student is "not found"
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Failures.NotFound<CreateLoginsResult>("Student");

        if (request.CreateStudentLogin && student.UserId is not null)
            return Failures.Conflict<CreateLoginsResult>("This student already has a login.");

        // All accounts are created together or not at all
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        CreatedLogin? studentLogin = null;
        CreatedLogin? guardianLogin = null;

        if (request.CreateStudentLogin)
        {
            var phone = PhoneHelper.Normalize(request.StudentPhone!);
            var created = await CreateUserAsync(student.Name, phone, UserRole.Student, orgId);
            if (created.Error is not null)
            {
                await tx.RollbackAsync(ct);
                return Failures.Conflict<CreateLoginsResult>(created.Error);
            }

            student.UserId = created.User!.Id;
            studentLogin = new CreatedLogin(created.User.Id, phone, created.Password, false);
        }

        if (request.CreateGuardianLogin)
        {
            var phone = PhoneHelper.Normalize(student.GuardianPhone);

            // One guardian account serves all of that guardian's children in this institution
            var existing = await _users.Users.FirstOrDefaultAsync(u =>
                u.OrganizationId == orgId && u.PhoneNumber == phone && u.Role == UserRole.Guardian, ct);

            ApplicationUser guardian;
            string? password = null;

            if (existing is null)
            {
                var created = await CreateUserAsync(student.GuardianName, phone, UserRole.Guardian, orgId);
                if (created.Error is not null)
                {
                    await tx.RollbackAsync(ct);
                    return Failures.Conflict<CreateLoginsResult>(created.Error);
                }

                guardian = created.User!;
                password = created.Password;
            }
            else
            {
                guardian = existing;
            }

            var linked = await _db.StudentGuardians
                .AnyAsync(g => g.StudentId == student.Id && g.GuardianUserId == guardian.Id, ct);

            if (!linked)
                _db.StudentGuardians.Add(new StudentGuardian { StudentId = student.Id, GuardianUserId = guardian.Id });

            guardianLogin = new CreatedLogin(guardian.Id, phone, password, existing is not null);
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return Result<CreateLoginsResult>.Success(new CreateLoginsResult(studentLogin, guardianLogin));
    }

    public async Task<Result<ParentTokenDto>> RegenerateParentTokenAsync(Guid studentId, CancellationToken ct)
    {
        var student = await _db.Students.FirstOrDefaultAsync(s => s.Id == studentId, ct);
        if (student is null) return Failures.NotFound<ParentTokenDto>("Student");

        // 64 hex characters from a cryptographic random generator
        student.ParentToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        await _db.SaveChangesAsync(ct);

        return Result<ParentTokenDto>.Success(new ParentTokenDto(student.ParentToken));
    }

    // The login phone is stored in PhoneNumber (not unique). UserName must be unique, so if the same
    // phone already exists in another institution a short institution suffix is added.
    // People still log in with just their phone number.
    private async Task<(ApplicationUser? User, string? Password, string? Error)> CreateUserAsync(
        string name, string phone, UserRole role, Guid orgId)
    {
        var userName = await _users.FindByNameAsync(phone) is null
            ? phone
            : $"{phone}#{orgId.ToString("N")[..8]}";

        if (await _users.FindByNameAsync(userName) is not null)
            return (null, null, "An account with this phone number already exists in this institution.");

        var password = PasswordGenerator.Generate();

        var user = new ApplicationUser
        {
            UserName = userName,
            PhoneNumber = phone,
            Name = name.Trim(),
            OrganizationId = orgId,
            Role = role,
            MustChangePassword = true
        };

        var create = await _users.CreateAsync(user, password);
        return create.Succeeded
            ? (user, password, null)
            : (null, null, string.Join(" ", create.Errors.Select(e => e.Description)));
    }
}