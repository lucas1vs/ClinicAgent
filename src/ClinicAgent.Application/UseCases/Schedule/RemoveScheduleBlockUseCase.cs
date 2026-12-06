using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.UseCases.Schedule;

// Libera o período de volta. As consultas já canceladas continuam canceladas.
public class RemoveScheduleBlockUseCase
{
    private readonly IScheduleBlockRepository _scheduleBlockRepository;

    public RemoveScheduleBlockUseCase(IScheduleBlockRepository scheduleBlockRepository)
    {
        _scheduleBlockRepository = scheduleBlockRepository;
    }

    public async Task ExecuteAsync(Guid scheduleBlockId)
    {
        var block = await _scheduleBlockRepository.GetByIdAsync(scheduleBlockId)
            ?? throw new KeyNotFoundException("Bloqueio não encontrado.");

        _scheduleBlockRepository.Remove(block);
        await _scheduleBlockRepository.SaveChangesAsync();
    }
}
