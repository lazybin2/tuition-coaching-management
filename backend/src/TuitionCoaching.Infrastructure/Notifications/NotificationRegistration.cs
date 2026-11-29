using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Notifications;

namespace TuitionCoaching.Infrastructure.Notifications;

public static class NotificationRegistration
{
    public static IServiceCollection AddNotificationModules(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<EmailSettings>(configuration.GetSection(EmailSettings.SectionName));

        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddHostedService<NotificationWorker>();

        return services;
    }
}