using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.UseCases.Services;

// Alterar a duração não muda consultas já marcadas, só as próximas.
public class UpdateServiceUseCase
{
    private readonly IServiceRepository _serviceRepository;
    private readonly IValidator<Service> _validator;

    public UpdateServiceUseCase(IServiceRepository serviceRepository, IValidator<Service> validator)
    {
        _serviceRepository = serviceRepository;
        _validator = validator;
    }

    public async Task<Service> ExecuteAsync(Guid serviceId, ServiceData data, bool isActive)
    {
        var service = await _serviceRepository.GetByIdAsync(serviceId)
            ?? throw new KeyNotFoundException("Serviço não encontrado.");

        var others = await _serviceRepository.ListByClinicAsync(service.ClinicId, onlyActive: false);

        if (others.Any(s => s.ServiceId != serviceId &&
                            string.Equals(s.Name, data.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Já existe um serviço com esse nome.");

        service.Update(data.Name, data.DurationMinutes, data.Price, data.Description);

        if (isActive)
            service.Activate();
        else
            service.Deactivate();

        await _validator.ValidateAndThrowAsync(service);
        await _serviceRepository.SaveChangesAsync();

        return service;
    }
}
