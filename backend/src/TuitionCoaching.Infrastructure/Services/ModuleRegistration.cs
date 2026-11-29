using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Accounts;
using TuitionCoaching.Application.Alerts;
using TuitionCoaching.Application.Attendance;
using TuitionCoaching.Application.Batches;
using TuitionCoaching.Application.Enrollments;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Application.Insights;
using TuitionCoaching.Application.Portal;
using TuitionCoaching.Application.Sessions;
using TuitionCoaching.Application.Students;
using TuitionCoaching.Application.Syllabus;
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
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IAlertService, AlertService>();
        services.AddScoped<IStudentAccountService, StudentAccountService>();
        services.AddScoped<IPortalService, PortalService>();
        services.AddScoped<ISyllabusService, SyllabusService>();
        services.AddScoped<IExamService, ExamService>();
        services.AddScoped<IInsightService, InsightService>();
        return services;
    }
}