using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Application.UseCases.Auth;
using ClinicAgent.Application.UseCases.Clinics;
using ClinicAgent.Application.UseCases.ClinicUsers;
using ClinicAgent.Application.UseCases.Jobs;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Application.UseCases.Patients;
using ClinicAgent.Application.UseCases.Privacy;
using ClinicAgent.Application.UseCases.Professionals;
using ClinicAgent.Application.UseCases.Schedule;
using ClinicAgent.Application.UseCases.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ClinicAgent.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(
        this IServiceCollection services)
    {
        // Validators
        services.AddValidatorsFromAssembly(
            typeof(DependencyInjection).Assembly);

        // Relógio (substituível nos testes)
        services.TryAddSingleton(TimeProvider.System);

        // Agenda
        services.AddScoped<AvailabilityService>();
        services.AddScoped<CalendarSync>();

        // Clinic Use Cases
        services.AddScoped<CreateClinicUseCase>();
        services.AddScoped<UpdateClinicUseCase>();
        services.AddScoped<RegisterClinicUseCase>();

        // Login e sessões
        services.AddScoped<LoginUseCase>();
        services.AddScoped<RefreshSessionUseCase>();
        services.AddScoped<ValidateSessionUseCase>();
        services.AddScoped<LogoutUseCase>();
        services.AddScoped<ChangePasswordUseCase>();
        services.AddScoped<PurgeExpiredSessionsUseCase>();

        // Equipe da clínica
        services.AddScoped<CreateClinicUserUseCase>();
        services.AddScoped<AssociateClinicUserUseCase>();
        services.AddScoped<ChangeClinicUserRoleUseCase>();
        services.AddScoped<DeactivateClinicUserUseCase>();
        services.AddScoped<BootstrapAdminUseCase>();

        // Service Use Cases
        services.AddScoped<CreateServiceUseCase>();
        services.AddScoped<UpdateServiceUseCase>();

        // Professional Use Cases
        services.AddScoped<CreateProfessionalUseCase>();
        services.AddScoped<UpdateWorkingHoursUseCase>();
        services.AddScoped<SetGoogleCalendarUseCase>();
        services.AddScoped<StartGoogleCalendarConnectionUseCase>();
        services.AddScoped<CompleteGoogleCalendarConnectionUseCase>();
        services.AddScoped<GetGoogleCalendarStatusUseCase>();
        services.AddScoped<DisconnectGoogleCalendarUseCase>();

        // Appointment Use Cases
        services.AddScoped<GetAvailableSlotsUseCase>();
        services.AddScoped<BookAppointmentUseCase>();
        services.AddScoped<ConfirmAppointmentUseCase>();
        services.AddScoped<ConfirmAttendanceUseCase>();
        services.AddScoped<CancelAppointmentUseCase>();
        services.AddScoped<CancelAppointmentByClinicUseCase>();
        services.AddScoped<RescheduleAppointmentUseCase>();

        // Assistente (ferramentas que o LLM chama)
        services.AddScoped<SchedulingToolsFactory>();
        services.AddScoped<AssistantSessionResolver>();
        // HandleChatMessageUseCase depende do IChatClient e só é registrado com a IA ligada (Infrastructure, AddAi).
        services.AddScoped<ReturnConversationToAssistantUseCase>();
        services.AddScoped<DeleteConversationUseCase>();
        services.AddScoped<PurgeConversationHistoryUseCase>();
        services.AddScoped<ToolExecutionReconciler>();

        // Rotinas automáticas
        services.AddScoped<ExpireHoldsUseCase>();
        services.AddScoped<AppointmentRemindersUseCase>();
        services.AddScoped<SyncCalendarEventsUseCase>();

        // Patient Use Cases
        services.AddScoped<RegisterPatientUseCase>();
        services.AddScoped<VerifyPatientEmailUseCase>();
        services.AddScoped<ResendPatientEmailCodeUseCase>();
        services.AddScoped<RegisterDependentUseCase>();
        services.AddScoped<AssignGuardianUseCase>();

        // Aviso de privacidade
        services.AddScoped<PrivacyConsentService>();
        services.AddScoped<PublishPrivacyNoticeUseCase>();
        services.AddScoped<GetPatientPrivacyUseCase>();
        services.AddScoped<RegisterPrivacyManifestationUseCase>();
        services.AddScoped<PrivacyReplyComposer>();

        // Schedule Use Cases
        services.AddScoped<BlockScheduleUseCase>();
        services.AddScoped<RemoveScheduleBlockUseCase>();

        return services;
    }
}
