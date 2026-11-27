using System.Collections.Concurrent;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace TuitionCoaching.API.Filters;

// Finds the FluentValidation validator for every action argument and runs it.
// Controllers and services never need to call validators by hand.
public class ValidationFilter : IAsyncActionFilter
{
    // Generic type construction is cached, so reflection runs once per type
    private static readonly ConcurrentDictionary<Type, Type> ValidatorTypes = new();

    private readonly IServiceProvider _services;

    public ValidationFilter(IServiceProvider services)
    {
        _services = services;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null) continue;

            var validatorType = ValidatorTypes.GetOrAdd(
                argument.GetType(), t => typeof(IValidator<>).MakeGenericType(t));

            if (_services.GetService(validatorType) is not IValidator validator) continue;

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument), context.HttpContext.RequestAborted);

            if (result.IsValid) continue;

            var errors = result.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

            var problem = new ValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation failed"
            };
            problem.Extensions["code"] = "validation";

            context.Result = new BadRequestObjectResult(problem);
            return;
        }

        await next();
    }
}