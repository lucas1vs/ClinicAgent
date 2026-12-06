using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.UseCases.Jobs;

// Reservas não confirmadas em 30 minutos passam para "Expirada" e liberam o horário.
public class ExpireHoldsUseCase
{
    private readonly IAppointmentRepository _appointmentRepository;
    private readonly TimeProvider _timeProvider;

    public ExpireHoldsUseCase(IAppointmentRepository appointmentRepository, TimeProvider timeProvider)
    {
        _appointmentRepository = appointmentRepository;
        _timeProvider = timeProvider;
    }

    public async Task<int> ExecuteAsync()
    {
        var expired = await _appointmentRepository.ListExpiredHoldsAsync(_timeProvider.GetUtcNow().UtcDateTime);

        foreach (var appointment in expired)
            appointment.MarkAsExpired();

        if (expired.Count > 0)
            await _appointmentRepository.SaveChangesAsync();

        return expired.Count;
    }
}
