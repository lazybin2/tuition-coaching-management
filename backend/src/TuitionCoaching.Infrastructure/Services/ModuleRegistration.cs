using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Accounts;
using TuitionCoaching.Application.Alerts;
using TuitionCoaching.Application.Attendance;
using TuitionCoaching.Application.Batches;
using TuitionCoaching.Application.Connections;
using TuitionCoaching.Application.Cycles;
using TuitionCoaching.Application.Enrollments;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Application.Insights;
using TuitionCoaching.Application.Members;
using TuitionCoaching.Application.Photos;
using TuitionCoaching.Application.Portal;
using TuitionCoaching.Application.Sessions;
using TuitionCoaching.Application.Students;
using TuitionCoaching.Application.Syllabus;
using TuitionCoaching.Application.Reports;
using TuitionCoaching.Application.Coaching;

namespace TuitionCoaching.Infrastructure.Services;

public static class ModuleRegistration
{
    // Register every new module service here
    public static IServiceCollection AddCoreModules(this IServiceCollection services)
    {
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IMemberService, MemberService>();
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<IBatchService, BatchService>();
        services.AddScoped<IEnrollmentService, EnrollmentService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddScoped<IAlertService, AlertService>();
        services.AddScoped<IPortalService, PortalService>();
        services.AddScoped<ISyllabusService, SyllabusService>();
        services.AddScoped<IExamService, ExamService>();
        services.AddScoped<IInsightService, InsightService>();
        services.AddScoped<IConnectionService, ConnectionService>();
        services.AddScoped<IPhotoService, PhotoService>();
        services.AddScoped<ICycleService, CycleService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IProfitLossService, ProfitLossService>();
        services.AddScoped<ICoachingSettingsService, CoachingSettingsService>();
        services.AddScoped<IAuditService, AuditService>();
        // Photos: optional "Uploads:PhotoFolder" setting, no extra configuration needed to start
        services.AddOptions<UploadSettings>()
            .Configure<IConfiguration>((options, config) =>
                config.GetSection(UploadSettings.SectionName).Bind(options));
        services.AddSingleton<IPhotoStorage, LocalPhotoStorage>();

        return services;
    }
}