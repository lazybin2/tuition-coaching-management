using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.API.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    protected IActionResult ToResult<T>(Result<T> result)
    {
        if (result.Succeeded) return Ok(result.Value);

        var status = result.ErrorCode switch
        {
            "validation" => StatusCodes.Status400BadRequest,
            "not_found" => StatusCodes.Status404NotFound,
            "conflict" => StatusCodes.Status409Conflict,
            "multiple_accounts" => StatusCodes.Status409Conflict,
            "forbidden" => StatusCodes.Status403Forbidden,
            "invalid_credentials" => StatusCodes.Status401Unauthorized,
            "invalid_token" => StatusCodes.Status401Unauthorized,
            "locked_out" => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status400BadRequest
        };

        var problem = new ProblemDetails { Status = status, Title = result.ErrorMessage };
        problem.Extensions["code"] = result.ErrorCode;
        return new ObjectResult(problem) { StatusCode = status };
    }
}