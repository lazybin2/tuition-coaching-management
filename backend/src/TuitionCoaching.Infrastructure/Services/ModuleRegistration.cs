using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Batches;
using TuitionCoaching.Application.Enrollments;
using TuitionCoaching.Application.Students;
using TuitionCoaching.Application.Users;

namespace TuitionCoaching.Infrastructure.Services;

public static class ModuleRegistration
{
    // Register every new module service here
    public static IServiceCollection AddCoreModules(this IServiceCollection services)
    {
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<IBatchService, BatchService>();
        services.AddScoped<IEnrollmentService, EnrollmentService>();
        return services;
    }
}