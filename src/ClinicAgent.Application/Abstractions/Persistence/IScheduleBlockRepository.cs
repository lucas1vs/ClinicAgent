using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IScheduleBlockRepository
{
    Task<ScheduleBlock?> GetByIdAsync(Guid scheduleBlockId);

    Task<IReadOnlyList<ScheduleBlock>> ListOverlappingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc);

    Task AddAsync(ScheduleBlock block);

    void Remove(ScheduleBlock block);

    Task SaveChangesAsync();
}
