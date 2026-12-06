using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Schedule;

public sealed record BlockScheduleResult(
    ScheduleBlock Block,
    IReadOnlyList<Guid> CancelledAppointmentIds);

// "Cancelar o dia": bloqueia o período, cancela as consultas e avisa os pacientes.
public class BlockScheduleUseCase
{
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IScheduleBlockRepository _scheduleBlockRepository;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly CalendarSync _calendarSync;
    private readonly IPatientNotificationService _notificationService;

    public BlockScheduleUseCase(
        IProfessionalRepository professionalRepository,
        IScheduleBlockRepository scheduleBlockRepository,
        IAppointmentRepository appointmentRepository,
        CalendarSync calendarSync,
        IPatientNotificationService notificationService)
    {
        _professionalRepository = professionalRepository;
        _scheduleBlockRepository = scheduleBlockRepository;
        _appointmentRepository = appointmentRepository;
        _calendarSync = calendarSync;
        _notificationService = notificationService;
    }

    public async Task<BlockScheduleResult> ExecuteAsync(
        Guid professionalId,
        DateTime startUtc,
        DateTime endUtc,
        string reason)
    {
        var professional = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        var block = new ScheduleBlock(professional.ProfessionalId, startUtc, endUtc, reason);

        var affected = await _appointmentRepository.ListActiveOverlappingAsync(
            professional.ProfessionalId, block.StartAt, block.EndAt);

        foreach (var appointment in affected)
        {
            appointment.Cancel(CancellationSource.Clinic);
            await _calendarSync.RemoveEventAsync(appointment);
        }

        await _scheduleBlockRepository.AddAsync(block);
        await _scheduleBlockRepository.SaveChangesAsync();

        foreach (var appointment in affected)
            await _notificationService.NotifyAppointmentCancelledByClinicAsync(appointment.AppointmentId);

        return new BlockScheduleResult(block, affected.Select(a => a.AppointmentId).ToList());
    }
}
