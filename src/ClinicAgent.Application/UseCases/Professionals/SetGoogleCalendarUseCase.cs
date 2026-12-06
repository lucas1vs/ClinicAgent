using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.UseCases.Professionals;

public class SetGoogleCalendarUseCase
{
    private readonly IProfessionalRepository _professionalRepository;

    public SetGoogleCalendarUseCase(IProfessionalRepository professionalRepository)
    {
        _professionalRepository = professionalRepository;
    }

    public async Task ExecuteAsync(Guid professionalId, string? googleCalendarId)
    {
        var professional = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        professional.SetGoogleCalendarId(googleCalendarId);

        await _professionalRepository.SaveChangesAsync();
    }
}
