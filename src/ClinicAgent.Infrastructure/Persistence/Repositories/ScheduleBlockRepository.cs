using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ScheduleBlockRepository : IScheduleBlockRepository
{
    private readonly AppDbContext _context;

    public ScheduleBlockRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ScheduleBlock?> GetByIdAsync(Guid scheduleBlockId) =>
        await _context.ScheduleBlocks.FirstOrDefaultAsync(b => b.ScheduleBlockId == scheduleBlockId);

    public async Task<IReadOnlyList<ScheduleBlock>> ListOverlappingAsync(
        Guid professionalId,
        DateTime fromUtc,
        DateTime toUtc) =>
        await _context.ScheduleBlocks
            .Where(b => b.ProfessionalId == professionalId && b.StartAt < toUtc && b.EndAt > fromUtc)
            .ToListAsync();

    public async Task AddAsync(ScheduleBlock block) =>
        await _context.ScheduleBlocks.AddAsync(block);

    public void Remove(ScheduleBlock block) =>
        _context.ScheduleBlocks.Remove(block);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
