using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Students;

namespace TuitionCoaching.API.Controllers;

[Route("api/students")]
[Authorize]
public class StudentsController : ApiControllerBase
{
    private readonly IStudentService _students;

    public StudentsController(IStudentService students) => _students = students;

    [HttpGet]
    [Authorize(Policy = Policies.StudentRead)]
    public async Task<IActionResult> List([FromQuery] StudentListQuery query, CancellationToken ct)
        => ToResult(await _students.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = Policies.StudentRead)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _students.GetAsync(id, ct));

    [HttpPost]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> Create(StudentRequest request, CancellationToken ct)
        => ToResult(await _students.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> Update(Guid id, StudentRequest request, CancellationToken ct)
        => ToResult(await _students.UpdateAsync(id, request, ct));

    // DELETE only deactivates the student
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        => ToResult(await _students.SetActiveAsync(id, false, ct));

    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct)
        => ToResult(await _students.SetActiveAsync(id, true, ct));

    [HttpPost("{id:guid}/parent-token/regenerate")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> RegenerateParentToken(Guid id, CancellationToken ct)
        => ToResult(await _students.RegenerateParentTokenAsync(id, ct));
}