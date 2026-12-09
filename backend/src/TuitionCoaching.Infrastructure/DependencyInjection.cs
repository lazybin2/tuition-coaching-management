using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Infrastructure.Auth;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;

namespace TuitionCoaching.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is missing.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                // Everyone now chooses their own password
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                // Email is the only way to log in
                options.User.RequireUniqueEmail = true;

                // Brute-force protection
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            // Needed for email verification and password reset tokens
            .AddTokenProvider<DataProtectorTokenProvider<ApplicationUser>>(TokenOptions.DefaultProvider);
        // The keys that protect email-verification and password-reset links are kept in the database,
        // so every server copy (and every restart) understands the same links
        services.AddDataProtection()
            .SetApplicationName("TuitionCoaching")
            .PersistKeysToDbContext<AppDbContext>();   

        services.Configure<JwtSettings>(configuration.GetSection(JwtSettings.SectionName));
        services.Configure<ExternalAuthSettings>(configuration.GetSection(ExternalAuthSettings.SectionName));

        services.AddSingleton<TokenService>();
        services.AddSingleton<ExternalTokenValidator>();
        services.AddScoped<IAuthService, AuthService>();

        return services;
    }
}