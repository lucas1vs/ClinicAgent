using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Professionals;

public sealed record WorkingHoursData(DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime);

// Substitui o expediente semanal inteiro do profissional.
public class UpdateWorkingHoursUseCase
{
    private readonly IProfessionalRepository _professionalRepository;

    public UpdateWorkingHoursUseCase(IProfessionalRepository professionalRepository)
    {
        _professionalRepository = professionalRepository;
    }

    public async Task<IReadOnlyCollection<WorkingHours>> ExecuteAsync(
        Guid professionalId,
        IReadOnlyCollection<WorkingHoursData> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);

        var professional = await _professionalRepository.GetByIdWithWorkingHoursAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        foreach (var existing in professional.WorkingHours.ToList())
            professional.RemoveWorkingHours(existing.WorkingHoursId);

        foreach (var range in ranges.OrderBy(r => r.DayOfWeek).ThenBy(r => r.StartTime))
            professional.AddWorkingHours(range.DayOfWeek, range.StartTime, range.EndTime);

        await _professionalRepository.SaveChangesAsync();

        return professional.WorkingHours.ToList();
    }
}
