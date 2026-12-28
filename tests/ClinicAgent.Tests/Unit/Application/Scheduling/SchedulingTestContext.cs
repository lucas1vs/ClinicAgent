using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Application.UseCases.Jobs;
using ClinicAgent.Application.UseCases.Schedule;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Infrastructure.Persistence;
using Microsoft.Extensions.Time.Testing;

namespace ClinicAgent.Tests.Unit.Application.Scheduling;

// Cenário padrão: clínica em São Paulo (UTC-3), profissional de seg a sex,
// 08:00-12:00 e 13:00-18:00, serviço de 60 minutos.
// "Agora" é segunda, 07/12/2026, 09:00 em São Paulo (12:00 UTC).
public sealed class SchedulingTestContext : IAsyncDisposable
{
    public static readonly DateOnly Monday = new(2026, 12, 7);
    public static readonly DateOnly Tuesday = Monday.AddDays(1);

    private readonly SqliteTestDatabase _database;
    private readonly AppDbContext? _contextOverride;

    public AppDbContext Context => _contextOverride ?? _database.Context;
    public FakeTimeProvider Time { get; }
    public FakeCalendarService Calendar { get; private init; } = new();
    public FakeNotificationService Notifications { get; private init; } = new();

    public Clinic Clinic { get; private set; } = null!;
    public Professional Professional { get; private set; } = null!;
    public Service Service { get; private set; } = null!;
    public Patient Patient { get; private set; } = null!;
    public Contact Contact { get; private set; } = null!;

    private SchedulingTestContext(SqliteTestDatabase database)
    {
        _database = database;
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    }

    private SchedulingTestContext(SchedulingTestContext source, AppDbContext context)
    {
        _database = source._database;
        _contextOverride = context;
        Time = source.Time;
        Calendar = source.Calendar;
        Notifications = source.Notifications;
        Clinic = source.Clinic;
        Professional = source.Professional;
        Service = source.Service;
        Patient = source.Patient;
        Contact = source.Contact;
    }

    // Mesmo cenário e relógio, com um DbContext novo no mesmo banco (uma segunda requisição).
    public SchedulingTestContext WithNewContext() => new(this, _database.CreateContext());

    public static async Task<SchedulingTestContext> CreateAsync()
    {
        var context = new SchedulingTestContext(await SqliteTestDatabase.CreateAsync());
        await context.SeedAsync();
        return context;
    }

    private async Task SeedAsync()
    {
        Clinic = new Clinic("Clínica Bem Estar", "+5511000000000", "Rua A, 100");
        Professional = new Professional(Clinic.ClinicId, "Ana", "Souza", "Estética", "ana@clinica.com");
        Professional.SetGoogleCalendarId("agenda-ana");

        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            Professional.AddWorkingHours(day, new TimeOnly(8, 0), new TimeOnly(12, 0));
            Professional.AddWorkingHours(day, new TimeOnly(13, 0), new TimeOnly(18, 0));
        }

        Service = new Service(Clinic.ClinicId, "Limpeza de pele", 60, 150m);

        Patient = new Patient("Maria", "Silva", "hmac", "encrypted");
        Patient.AssignToClinic(Clinic.ClinicId);
        Patient.SetEmail("maria@email.com");
        Patient.MarkEmailAsVerified();

        Contact = new Contact("+5511999999999");

        var authorization = new PatientContactAuthorization(Patient.PatientId, Contact.ContactId, null);
        authorization.Accept();

        Context.AddRange(Clinic, Professional, Service, Patient, Contact, authorization);
        await Context.SaveChangesAsync();
    }

    // Converte um horário de São Paulo para UTC.
    public static DateTime Local(DateOnly date, int hour, int minute = 0) =>
        DateTime.SpecifyKind(date.ToDateTime(new TimeOnly(hour, minute)).AddHours(3), DateTimeKind.Utc);

    public AvailabilityService Availability => new(
        new ClinicRepository(Context),
        new ProfessionalRepository(Context),
        new AppointmentRepository(Context),
        new ScheduleBlockRepository(Context),
        Calendar,
        Time);

    public CalendarSync CalendarSync => new(Calendar);

    public ExpireHoldsUseCase ExpireHolds => new(new AppointmentRepository(Context), Time);

    public AppointmentRemindersUseCase Reminders => new(new AppointmentRepository(Context), Notifications, Time);

    public SyncCalendarEventsUseCase SyncCalendar => new(new AppointmentRepository(Context), CalendarSync, Time);

    public ConfirmAttendanceUseCase ConfirmAttendance => new(
        new AppointmentRepository(Context), new PatientContactAuthorizationRepository(Context), Time);

    public BookAppointmentUseCase Book => new(
        new PatientRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        new ProfessionalRepository(Context),
        new ServiceRepository(Context),
        new AppointmentRepository(Context),
        Availability,
        Time);

    public ConfirmAppointmentUseCase Confirm => new(
        new AppointmentRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        new PatientRepository(Context),
        new ProfessionalRepository(Context),
        new ServiceRepository(Context),
        CalendarSync,
        Time);

    public CancelAppointmentUseCase Cancel => new(
        new AppointmentRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        CalendarSync,
        Time);

    public RescheduleAppointmentUseCase Reschedule => new(
        new AppointmentRepository(Context),
        new PatientContactAuthorizationRepository(Context),
        new PatientRepository(Context),
        new ProfessionalRepository(Context),
        new ServiceRepository(Context),
        new ClinicRepository(Context),
        Availability,
        CalendarSync,
        Time);

    public BlockScheduleUseCase BlockSchedule => new(
        new ProfessionalRepository(Context),
        new ScheduleBlockRepository(Context),
        new AppointmentRepository(Context),
        CalendarSync,
        Notifications);

    public Task<Appointment> BookAsync(DateTime startUtc) =>
        Book.ExecuteAsync(new BookAppointmentCommand(
            Patient.PatientId, Contact.ContactId, Professional.ProfessionalId, Service.ServiceId, startUtc));

    public async Task<Appointment> BookAndConfirmAsync(DateTime startUtc)
    {
        var appointment = await BookAsync(startUtc);
        return await Confirm.ExecuteAsync(appointment.AppointmentId, Contact.ContactId);
    }

    public ValueTask DisposeAsync() => _contextOverride is null ? _database.DisposeAsync() : _contextOverride.DisposeAsync();
}

public sealed class FakeCalendarService : ICalendarService
{
    public List<BusyPeriod> Busy { get; } = [];
    public Dictionary<string, CalendarEvent> Events { get; } = [];

    public int CreateCalls { get; private set; }

    // Qualquer acesso ao Google Agenda, inclusive só para ler os horários ocupados.
    public int Calls { get; private set; }

    // Simula o Google Agenda fora do ar.
    public bool Unavailable { get; set; }

    private void ThrowIfUnavailable()
    {
        Calls++;

        if (Unavailable)
            throw new CalendarUnavailableException("Google Agenda fora do ar (teste).");
    }

    public Task<IReadOnlyList<BusyPeriod>> GetBusyPeriodsAsync(
        Guid professionalId, string calendarId, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();

        return Task.FromResult<IReadOnlyList<BusyPeriod>>(
            Busy.Concat(Events.Values.Select(e => new BusyPeriod(e.StartUtc, e.EndUtc))).ToList());
    }

    public Task<string> CreateEventAsync(
        Guid professionalId, string calendarId, CalendarEvent calendarEvent, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        var id = calendarEvent.EventId ?? Guid.NewGuid().ToString("N");
        CreateCalls++;
        Events[id] = calendarEvent;
        return Task.FromResult(id);
    }

    public Task DeleteEventAsync(Guid professionalId, string calendarId, string eventId, CancellationToken cancellationToken = default)
    {
        ThrowIfUnavailable();
        Events.Remove(eventId);
        return Task.CompletedTask;
    }
}

public sealed class FakeNotificationService : IPatientNotificationService
{
    public List<Guid> CancelledByClinic { get; } = [];
    public List<Guid> Reminders { get; } = [];
    public bool FailReminders { get; set; }

    public Task SendAppointmentReminderAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        if (FailReminders)
            throw new InvalidOperationException("WhatsApp fora do ar (teste).");

        Reminders.Add(appointmentId);
        return Task.CompletedTask;
    }

    public Task NotifyAppointmentCancelledByClinicAsync(Guid appointmentId, CancellationToken cancellationToken = default)
    {
        CancelledByClinic.Add(appointmentId);
        return Task.CompletedTask;
    }
}
