using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Accounts;

namespace TuitionCoaching.API.Controllers;

[Route("api/students/{id:guid}")]
public class StudentAccountsController : ApiControllerBase
{
    private readonly IStudentAccountService _accounts;

    public StudentAccountsController(IStudentAccountService accounts) => _accounts = accounts;

    // Creates the student and/or guardian login. Passwords are returned only once.
    [HttpPost("create-login")]
    [Authorize(Policy = Policies.AccountCreate)]
    public async Task<IActionResult> CreateLogins(Guid id, CreateLoginsRequest request, CancellationToken ct)
        => ToResult(await _accounts.CreateLoginsAsync(id, request, ct));

    // Use this if a private report link was shared by mistake
    [HttpPost("parent-token/regenerate")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> RegenerateToken(Guid id, CancellationToken ct)
        => ToResult(await _accounts.RegenerateParentTokenAsync(id, ct));
}