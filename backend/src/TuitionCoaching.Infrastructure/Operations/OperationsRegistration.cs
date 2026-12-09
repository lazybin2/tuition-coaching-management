using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Operations;
using TuitionCoaching.Infrastructure.Services;

namespace TuitionCoaching.Infrastructure.Operations;

public static class OperationsRegistration
{
    public static IServiceCollection AddOperationsModules(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CleanupSettings>(configuration.GetSection(CleanupSettings.SectionName));

        services.AddScoped<ICleanupService, CleanupService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IHolidayService, HolidayService>();

        services.AddHostedService<CleanupWorker>();

        return services;
    }
}