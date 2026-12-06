using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Appointments;

// Verificações comuns aos casos de uso feitos pelo paciente.
internal static class AppointmentAccess
{
    public static async Task<Appointment> GetForContactAsync(
        IAppointmentRepository appointmentRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        Guid appointmentId,
        Guid contactId)
    {
        if (appointmentId == Guid.Empty)
            throw new ArgumentException("A consulta é obrigatória.", nameof(appointmentId));

        if (contactId == Guid.Empty)
            throw new ArgumentException("O contato é obrigatório.", nameof(contactId));

        var appointment = await appointmentRepository.GetByIdAsync(appointmentId)
            ?? throw new KeyNotFoundException("Consulta não encontrada.");

        var authorized = await authorizationRepository.IsContactAuthorizedAsync(
            appointment.PatientId, contactId);

        // Mesmo erro de "não encontrada" para não revelar consultas de outras pessoas.
        if (!authorized)
            throw new KeyNotFoundException("Consulta não encontrada.");

        return appointment;
    }
}
