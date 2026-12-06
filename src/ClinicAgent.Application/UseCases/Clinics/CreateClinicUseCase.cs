using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Clinics;

public sealed record ClinicData(
    string Name,
    string PhoneNumber,
    string Address,
    string? TimeZoneId,
    string? PixKey,
    string? Information);

public class CreateClinicUseCase
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IValidator<Clinic> _validator;

    public CreateClinicUseCase(IClinicRepository clinicRepository, IValidator<Clinic> validator)
    {
        _clinicRepository = clinicRepository;
        _validator = validator;
    }

    public async Task<Clinic> ExecuteAsync(ClinicData data)
    {
        var clinic = new Clinic(
            data.Name,
            data.PhoneNumber,
            data.Address,
            data.TimeZoneId ?? Clinic.DefaultTimeZoneId);

        clinic.SetPixKey(data.PixKey);
        clinic.SetInformation(data.Information);

        await _validator.ValidateAndThrowAsync(clinic);

        await _clinicRepository.AddAsync(clinic);
        await _clinicRepository.SaveChangesAsync();

        return clinic;
    }
}
