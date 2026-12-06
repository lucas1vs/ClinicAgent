using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Clinics;

public class UpdateClinicUseCase
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IValidator<Clinic> _validator;

    public UpdateClinicUseCase(IClinicRepository clinicRepository, IValidator<Clinic> validator)
    {
        _clinicRepository = clinicRepository;
        _validator = validator;
    }

    public async Task<Clinic> ExecuteAsync(Guid clinicId, ClinicData data)
    {
        var clinic = await _clinicRepository.GetByIdAsync(clinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        clinic.UpdateDetails(
            data.Name,
            data.PhoneNumber,
            data.Address,
            data.TimeZoneId ?? clinic.TimeZoneId);

        clinic.SetPixKey(data.PixKey);
        clinic.SetInformation(data.Information);

        await _validator.ValidateAndThrowAsync(clinic);
        await _clinicRepository.SaveChangesAsync();

        return clinic;
    }
}
