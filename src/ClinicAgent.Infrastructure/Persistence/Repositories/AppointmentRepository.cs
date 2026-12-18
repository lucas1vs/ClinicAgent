using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class AppointmentRepository : IAppointmentRepository
{
    private readonly AppDbContext _context;

    public AppointmentRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Appointment?> GetByIdAsync(Guid appointmentId) =>
        await _context.Appointments.FirstOrDefaultAsync(a => a.AppointmentId == appointmentId);

    public async Task<Appointment?> GetByIdempotencyKeyAsync(string idempotencyKey) =>
        await _context.Appointments.FirstOrDefaultAsync(a => a.IdempotencyKey == idempotencyKey);

    public async Task<IReadOnlyList<Appointment>> ListExpiredHoldsAsync(DateTime nowUtc) =>
        await _context.Appointments
            .Where(a => a.Status == AppointmentStatus.Pending && a.HoldExpiresAt <= nowUtc)
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListWithoutReminderAsync(DateTime fromUtc, DateTime toUtc) =>
        await _context.Appointments
            .Where(a => a.Status == AppointmentStatus.Confirmed &&
                        a.ReminderSentAt == null &&
                        a.StartAt > fromUtc && a.StartAt <= toUtc)
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListUnansweredRemindersAsync(DateTime startsBeforeUtc) =>
        await _context.Appointments
            .Where(a => a.Status == AppointmentStatus.Confirmed &&
                        a.ReminderSentAt != null &&
                        a.ReminderAnsweredAt == null &&
                        !a.ReminderUnanswered &&
                        a.StartAt <= startsBeforeUtc)
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListCalendarOutOfSyncAsync(DateTime nowUtc) =>
        await _context.Appointments
            .Include(a => a.Professional)
            .Include(a => a.Service)
            .Include(a => a.Patient)
            .Where(a =>
                (a.Status == AppointmentStatus.Confirmed &&
                 a.GoogleEventId == null &&
                 a.StartAt > nowUtc &&
                 a.Professional.GoogleCalendarId != null) ||
                (a.Status != AppointmentStatus.Confirmed &&
                 a.Status != AppointmentStatus.Pending &&
                 a.GoogleEventId != null))
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListByProfessionalAsync(
        Guid professionalId, DateTime fromUtc, DateTime toUtc) =>
        await _context.Appointments
            .Where(a => a.ProfessionalId == professionalId && a.StartAt < toUtc && a.EndAt > fromUtc)
            .OrderBy(a => a.StartAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListUpcomingByPatientsAsync(
        Guid clinicId, IReadOnlyCollection<Guid> patientIds, DateTime nowUtc) =>
        await _context.Appointments
            .Include(a => a.Patient)
            .Include(a => a.Service)
            .Include(a => a.Professional)
            .Where(a => a.Professional.ClinicId == clinicId &&
                        patientIds.Contains(a.PatientId) &&
                        a.StartAt > nowUtc &&
                        (a.Status == AppointmentStatus.Confirmed ||
                         (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > nowUtc)))
            .OrderBy(a => a.StartAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListOccupyingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc) =>
        await _context.Appointments
            .Where(a => a.ProfessionalId == professionalId &&
                        a.StartAt < toUtc && a.EndAt > fromUtc &&
                        (a.Status == AppointmentStatus.Confirmed ||
                         (a.Status == AppointmentStatus.Pending && a.HoldExpiresAt > nowUtc)))
            .ToListAsync();

    public async Task<IReadOnlyList<Appointment>> ListActiveOverlappingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc) =>
        await _context.Appointments
            .Where(a => a.ProfessionalId == professionalId &&
                        a.StartAt < toUtc && a.EndAt > fromUtc &&
                        (a.Status == AppointmentStatus.Pending ||
                         a.Status == AppointmentStatus.Confirmed))
            .ToListAsync();

    public async Task<int> CountReschedulesByPatientAsync(
        Guid patientId,
        DateTime fromUtc,
        DateTime toUtc) =>
        await _context.Appointments
            .CountAsync(a => a.PatientId == patientId &&
                             a.RescheduledFromAppointmentId != null &&
                             a.CreatedAt >= fromUtc && a.CreatedAt < toUtc);

    public async Task AddAsync(Appointment appointment) =>
        await _context.Appointments.AddAsync(appointment);

    public async Task SaveChangesAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (IsSlotConflict(exception))
        {
            // Índice único (profissional + início) para consultas ativas: outra pessoa pegou o horário.
            throw new InvalidOperationException("Horário indisponível.", exception);
        }
    }

    private static bool IsSlotConflict(DbUpdateException exception)
    {
        var message = exception.InnerException?.Message ?? string.Empty;

        // SQL Server cita o nome do índice; o SQLite cita as colunas.
        return message.Contains("IX_Appointments_ProfessionalId_StartAt", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("Appointments.ProfessionalId, Appointments.StartAt", StringComparison.OrdinalIgnoreCase);
    }
}
