using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Infrastructure.Services.Calendar;
using ClinicAgent.Infrastructure.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection")));

        // Repositories
        services.AddScoped<IClinicRepository, ClinicRepository>();
        services.AddScoped<IProfessionalRepository, ProfessionalRepository>();
        services.AddScoped<IServiceRepository, ServiceRepository>();
        services.AddScoped<IAppointmentRepository, AppointmentRepository>();
        services.AddScoped<IScheduleBlockRepository, ScheduleBlockRepository>();
        services.AddScoped<IPatientRepository, PatientRepository>();
        services.AddScoped<IPatientContactAuthorizationRepository, PatientContactAuthorizationRepository>();

        // Calendar (Google Agenda entra em um PR próprio)
        services.AddScoped<ICalendarService, NullCalendarService>();

        // Notifications (WhatsApp entra por último)
        services.AddScoped<IPatientNotificationService, LoggingPatientNotificationService>();

        return services;
    }
}
