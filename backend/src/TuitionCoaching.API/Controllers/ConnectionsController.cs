using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Connections;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
public class ConnectionsController : ApiControllerBase
{
    private readonly IConnectionService _connections;

    public ConnectionsController(IConnectionService connections) => _connections = connections;

    // ---------- Teacher / Owner / Staff ----------

    // Exact email only. kind = Student | Guardian
    [HttpGet("connections/search")]
    [Authorize(Policy = Policies.ConnectionManage)]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> Search(
        [FromQuery] string? email, [FromQuery] ConnectionKind kind, CancellationToken ct)
        => ToResult(await _connections.SearchAsync(email ?? string.Empty, kind, ct));

    [HttpGet("students/{id:guid}/connections")]
    [Authorize(Policy = Policies.ConnectionManage)]
    public async Task<IActionResult> ListForStudent(Guid id, CancellationToken ct)
        => ToResult(await _connections.ListForStudentAsync(id, ct));

    [HttpPost("students/{id:guid}/connections")]
    [Authorize(Policy = Policies.ConnectionManage)]
    public async Task<IActionResult> Request(Guid id, ConnectionRequestInput request, CancellationToken ct)
        => ToResult(await _connections.RequestAsync(id, request, ct));

    [HttpDelete("connections/{id:guid}")]
    [Authorize(Policy = Policies.ConnectionManage)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
        => ToResult(await _connections.RevokeAsync(id, ct));

    // ---------- Student / Guardian ----------

    [HttpGet("me/connections")]
    [Authorize(Policy = Policies.PersonalAccount)]
    public async Task<IActionResult> Mine(CancellationToken ct)
        => ToResult(await _connections.ListMineAsync(ct));

    [HttpPost("me/connections/{id:guid}/accept")]
    [Authorize(Policy = Policies.PersonalAccount)]
    public async Task<IActionResult> Accept(Guid id, CancellationToken ct)
        => ToResult(await _connections.AcceptAsync(id, ct));

    [HttpPost("me/connections/{id:guid}/decline")]
    [Authorize(Policy = Policies.PersonalAccount)]
    public async Task<IActionResult> Decline(Guid id, CancellationToken ct)
        => ToResult(await _connections.DeclineAsync(id, ct));

    // Disconnect myself after accepting
    [HttpDelete("me/connections/{id:guid}")]
    [Authorize(Policy = Policies.PersonalAccount)]
    public async Task<IActionResult> Leave(Guid id, CancellationToken ct)
        => ToResult(await _connections.LeaveAsync(id, ct));
}