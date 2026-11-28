using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Dashboard;
using TuitionCoaching.Application.Fees;
using TuitionCoaching.Application.OnlinePayments;
using TuitionCoaching.Application.Payments;
using TuitionCoaching.Application.Receipts;
using TuitionCoaching.Infrastructure.Services;

namespace TuitionCoaching.Infrastructure.Payments;

public static class FinanceRegistration
{
    public static IServiceCollection AddFinanceModules(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PaymentSettings>(configuration.GetSection(PaymentSettings.SectionName));
        services.Configure<SslCommerzSettings>(configuration.GetSection(SslCommerzSettings.SectionName));
        services.Configure<StripeSettings>(configuration.GetSection(StripeSettings.SectionName));

        // IHttpClientFactory reuses connections, so heavy traffic does not exhaust sockets
        services.AddHttpClient<SslCommerzGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddHttpClient<StripeGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));

        services.AddTransient<IPaymentGateway>(sp => sp.GetRequiredService<SslCommerzGateway>());
        services.AddTransient<IPaymentGateway>(sp => sp.GetRequiredService<StripeGateway>());
        services.AddTransient<IStripeWebhookVerifier>(sp => sp.GetRequiredService<StripeGateway>());

        services.AddScoped<IFeeService, FeeService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IOnlinePaymentService, OnlinePaymentService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IReceiptService, ReceiptService>();

        return services;
    }
}