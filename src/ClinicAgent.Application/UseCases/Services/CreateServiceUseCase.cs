using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Services;

public sealed record ServiceData(
    string Name,
    int DurationMinutes,
    decimal Price,
    string? Description);

public class CreateServiceUseCase
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IValidator<Service> _validator;

    public CreateServiceUseCase(
        IClinicRepository clinicRepository,
        IServiceRepository serviceRepository,
        IValidator<Service> validator)
    {
        _clinicRepository = clinicRepository;
        _serviceRepository = serviceRepository;
        _validator = validator;
    }

    public async Task<Service> ExecuteAsync(Guid clinicId, ServiceData data)
    {
        _ = await _clinicRepository.GetByIdAsync(clinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var existing = await _serviceRepository.ListByClinicAsync(clinicId, onlyActive: false);

        if (existing.Any(s => string.Equals(s.Name, data.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Já existe um serviço com esse nome.");

        var service = new Service(clinicId, data.Name, data.DurationMinutes, data.Price, data.Description);

        await _validator.ValidateAndThrowAsync(service);

        await _serviceRepository.AddAsync(service);
        await _serviceRepository.SaveChangesAsync();

        return service;
    }
}
