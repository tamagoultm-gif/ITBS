using ITBS.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITBS.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<AuditService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<NotificationQueryService>();
        services.AddScoped<AuthService>();
        services.AddScoped<ReferenceDataService>();
        services.AddScoped<ApplicationService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<AdminApplicationService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<ClassroomService>();
        services.AddScoped<TrainingService>();
        services.AddScoped<CalendarService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<UserAdminService>();
        return services;
    }
}
