using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Services.Scheduling;

namespace ClinicAgent.Application.UseCases.Appointments;

public class GetAvailableSlotsUseCase
{
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly AvailabilityService _availabilityService;

    public GetAvailableSlotsUseCase(
        IProfessionalRepository professionalRepository,
        IServiceRepository serviceRepository,
        AvailabilityService availabilityService)
    {
        _professionalRepository = professionalRepository;
        _serviceRepository = serviceRepository;
        _availabilityService = availabilityService;
    }

    public async Task<IReadOnlyList<TimeSlot>> ExecuteAsync(
        Guid professionalId,
        Guid serviceId,
        DateOnly fromDate,
        DateOnly toDate)
    {
        var professional = await _professionalRepository.GetByIdWithWorkingHoursAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        var service = await _serviceRepository.GetByIdAsync(serviceId)
            ?? throw new KeyNotFoundException("Serviço não encontrado.");

        if (!professional.IsActive || !service.IsActive || service.ClinicId != professional.ClinicId)
            return [];

        return await _availabilityService.GetAvailableSlotsAsync(professional, service, fromDate, toDate);
    }
}
