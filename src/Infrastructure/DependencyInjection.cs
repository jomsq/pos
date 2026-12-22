using Application.Common;
using Application.Email;
using Domain.Entities;
using Infrastructure.Email;
using Infrastructure.Persistence;
using Infrastructure.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddDbContext<PosDbContext>((sp, options) =>
        {
            var connection = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default");
            if (string.IsNullOrWhiteSpace(connection))
            {
                throw new InvalidOperationException("ConnectionStrings:Default is not configured.");
            }

            options.UseNpgsql(connection).UseSnakeCaseNamingConvention();
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<PosDbContext>());

        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
                options.Password.RequiredLength = 8;
            })
            .AddEntityFrameworkStores<PosDbContext>();

        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<FirstRunBootstrap>();

        // Email: requests queue messages; a background service sends them with Mailtrap.
        services.AddOptions<MailtrapOptions>().BindConfiguration(MailtrapOptions.Section);
        services.AddHttpClient<IEmailService, MailtrapEmailService>(client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddSingleton<ChannelEmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<ChannelEmailQueue>());
        services.AddHostedService<EmailBackgroundService>();
        return services;
    }
}
