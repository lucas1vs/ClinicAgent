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
