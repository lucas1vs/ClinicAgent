using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Professionals;

public sealed record ProfessionalData(
    string FirstName,
    string LastName,
    string Specialty,
    string Email,
    string? GoogleCalendarId);

public class CreateProfessionalUseCase
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IValidator<Professional> _validator;

    public CreateProfessionalUseCase(
        IClinicRepository clinicRepository,
        IProfessionalRepository professionalRepository,
        IValidator<Professional> validator)
    {
        _clinicRepository = clinicRepository;
        _professionalRepository = professionalRepository;
        _validator = validator;
    }

    public async Task<Professional> ExecuteAsync(Guid clinicId, ProfessionalData data)
    {
        _ = await _clinicRepository.GetByIdAsync(clinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var professional = new Professional(
            clinicId, data.FirstName, data.LastName, data.Specialty, data.Email);

        professional.SetGoogleCalendarId(data.GoogleCalendarId);

        await _validator.ValidateAndThrowAsync(professional);

        await _professionalRepository.AddAsync(professional);
        await _professionalRepository.SaveChangesAsync();

        return professional;
    }
}
