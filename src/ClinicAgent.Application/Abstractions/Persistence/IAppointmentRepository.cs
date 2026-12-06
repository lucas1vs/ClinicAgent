using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IAppointmentRepository
{
    Task<Appointment?> GetByIdAsync(Guid appointmentId);

    // Consultas que ocupam o horário: confirmadas ou pendentes com reserva ainda válida.
    Task<IReadOnlyList<Appointment>> ListOccupyingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime nowUtc);

    // Consultas ativas (pendentes ou confirmadas) que se sobrepõem ao período.
    Task<IReadOnlyList<Appointment>> ListActiveOverlappingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc);

    // Quantas remarcações o paciente fez no período (novas consultas criadas a partir de outra).
    Task<int> CountReschedulesByPatientAsync(
        Guid patientId,
        DateTime fromUtc,
        DateTime toUtc);

    Task AddAsync(Appointment appointment);

    Task SaveChangesAsync();
}
