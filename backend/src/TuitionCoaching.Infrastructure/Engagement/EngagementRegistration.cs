using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Infrastructure.Services;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Application.Announcements;

namespace TuitionCoaching.Infrastructure.Engagement;

public static class EngagementRegistration
{
    public static IServiceCollection AddEngagementModules(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SchedulerSettings>(configuration.GetSection(SchedulerSettings.SectionName));

        services.AddScoped<InboxWriter>();
        services.AddScoped<DigestBuilder>();
        services.AddScoped<ExamNotifier>();
        services.AddScoped<AnnouncementDelivery>();
        services.AddScoped<IAnnouncementService, AnnouncementService>();
        services.AddScoped<IPlatformAnnouncementService, PlatformAnnouncementService>();
        services.AddScoped<INotificationPreferenceService, NotificationPreferenceService>();
        services.AddScoped<IExamScheduleService, ExamScheduleService>();
        services.AddScoped<IInboxService, InboxService>();
        services.AddScoped<IReminderService, ReminderService>();
        services.AddScoped<IReportDigestService, ReportDigestService>();
        services.AddScoped<ISchedulerService, SchedulerService>();

        // IHttpClientFactory reuses connections
        services.AddHttpClient<ExpoPushSender>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<IPushSender>(sp => sp.GetRequiredService<ExpoPushSender>());

        services.AddHostedService<SchedulerWorker>();
        services.AddHostedService<PushWorker>();

        return services;
    }
}