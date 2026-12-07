using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Policies;

namespace ClinicAgent.Application.Services.Scheduling;

public sealed record TimeSlot(DateTime StartUtc, DateTime EndUtc);

// Calcula os horários livres:
// expediente - antecedência mínima/máxima - consultas que ocupam - bloqueios - eventos do Google Agenda.
public class AvailabilityService
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly IScheduleBlockRepository _scheduleBlockRepository;
    private readonly ICalendarService _calendarService;
    private readonly TimeProvider _timeProvider;

    public AvailabilityService(
        IClinicRepository clinicRepository,
        IProfessionalRepository professionalRepository,
        IAppointmentRepository appointmentRepository,
        IScheduleBlockRepository scheduleBlockRepository,
        ICalendarService calendarService,
        TimeProvider timeProvider)
    {
        _clinicRepository = clinicRepository;
        _professionalRepository = professionalRepository;
        _appointmentRepository = appointmentRepository;
        _scheduleBlockRepository = scheduleBlockRepository;
        _calendarService = calendarService;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<TimeSlot>> GetAvailableSlotsAsync(
        Professional professional,
        Service service,
        DateOnly fromDate,
        DateOnly toDate,
        Guid? ignoreAppointmentId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(professional);
        ArgumentNullException.ThrowIfNull(service);

        if (toDate < fromDate)
            throw new ArgumentException("A data final deve ser igual ou posterior à inicial.");

        var clinic = await _clinicRepository.GetByIdAsync(professional.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(clinic.TimeZoneId);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var earliestStart = nowUtc.Add(SchedulingPolicy.MinimumBookingNotice);
        var latestStart = nowUtc.Add(SchedulingPolicy.MaximumBookingAdvance);

        // Período em UTC que cobre os dias pedidos no fuso da clínica.
        var rangeStartUtc = ToUtc(fromDate.ToDateTime(TimeOnly.MinValue), timeZone);
        var rangeEndUtc = ToUtc(toDate.AddDays(1).ToDateTime(TimeOnly.MinValue), timeZone);

        if (rangeEndUtc <= earliestStart || rangeStartUtc > latestStart)
            return [];

        var busy = await GetBusyPeriodsAsync(
            professional, rangeStartUtc, rangeEndUtc, nowUtc, ignoreAppointmentId, cancellationToken);

        var slots = new List<TimeSlot>();

        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            var ranges = professional.WorkingHours
                .Where(w => w.DayOfWeek == date.DayOfWeek)
                .OrderBy(w => w.StartTime);

            foreach (var range in ranges)
            {
                var localStart = date.ToDateTime(range.StartTime);
                var localEnd = date.ToDateTime(range.EndTime);

                for (var local = localStart;
                     local.Add(service.Duration) <= localEnd;
                     local = local.Add(SchedulingPolicy.SlotInterval))
                {
                    var startUtc = ToUtc(local, timeZone);
                    var endUtc = startUtc.Add(service.Duration);

                    if (startUtc < earliestStart || startUtc > latestStart)
                        continue;

                    if (busy.Any(b => startUtc < b.EndUtc && b.StartUtc < endUtc))
                        continue;

                    slots.Add(new TimeSlot(startUtc, endUtc));
                }
            }
        }

        return slots;
    }

    public async Task<bool> IsSlotAvailableAsync(
        Professional professional,
        Service service,
        DateTime startUtc,
        Guid? ignoreAppointmentId = null,
        CancellationToken cancellationToken = default)
    {
        if (startUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("O horário deve estar em UTC.");

        var clinic = await _clinicRepository.GetByIdAsync(professional.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(clinic.TimeZoneId);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(startUtc, timeZone));

        var slots = await GetAvailableSlotsAsync(
            professional, service, localDate, localDate, ignoreAppointmentId, cancellationToken);

        return slots.Any(s => s.StartUtc == startUtc);
    }

    private async Task<List<BusyPeriod>> GetBusyPeriodsAsync(
        Professional professional,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc,
        Guid? ignoreAppointmentId,
        CancellationToken cancellationToken)
    {
        var busy = new List<BusyPeriod>();

        var appointments = await _appointmentRepository.ListOccupyingAsync(
            professional.ProfessionalId, fromUtc, toUtc, nowUtc);

        busy.AddRange(appointments
            .Where(a => a.AppointmentId != ignoreAppointmentId)
            .Select(a => WithGap(a.StartAt, a.EndAt)));

        var blocks = await _scheduleBlockRepository.ListOverlappingAsync(
            professional.ProfessionalId, fromUtc, toUtc);

        busy.AddRange(blocks.Select(b => new BusyPeriod(b.StartAt, b.EndAt)));

        if (professional.GoogleCalendarId is not null)
        {
            var googleBusy = await _calendarService.GetBusyPeriodsAsync(
                professional.ProfessionalId,
                professional.GoogleCalendarId, fromUtc, toUtc, cancellationToken);

            // Os eventos criados pelo próprio sistema já aparecem como consulta;
            // ao remarcar, o evento da consulta antiga não deve bloquear o novo horário.
            var ignored = appointments
                .Where(a => a.AppointmentId == ignoreAppointmentId)
                .Select(a => (a.StartAt, a.EndAt))
                .ToHashSet();

            busy.AddRange(googleBusy
                .Where(g => !ignored.Contains((g.StartUtc, g.EndUtc)))
                .Select(g => WithGap(g.StartUtc, g.EndUtc)));
        }

        return busy;
    }

    // Consultas e eventos ocupam também o intervalo de 10 minutos antes e depois.
    // Bloqueios de agenda não ganham intervalo: valem exatamente o período bloqueado.
    private static BusyPeriod WithGap(DateTime startUtc, DateTime endUtc) =>
        new(startUtc - SchedulingPolicy.AppointmentGap, endUtc + SchedulingPolicy.AppointmentGap);

    private static DateTime ToUtc(DateTime local, TimeZoneInfo timeZone) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), timeZone);
}
