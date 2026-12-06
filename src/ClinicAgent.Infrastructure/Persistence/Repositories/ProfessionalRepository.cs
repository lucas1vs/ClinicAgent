using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ProfessionalRepository : IProfessionalRepository
{
    private readonly AppDbContext _context;

    public ProfessionalRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Professional?> GetByIdAsync(Guid professionalId) =>
        await _context.Professionals.FirstOrDefaultAsync(p => p.ProfessionalId == professionalId);

    public async Task<Professional?> GetByIdWithWorkingHoursAsync(Guid professionalId) =>
        await _context.Professionals
            .Include(p => p.WorkingHours)
            .FirstOrDefaultAsync(p => p.ProfessionalId == professionalId);

    public async Task<IReadOnlyList<Professional>> ListByClinicAsync(Guid clinicId) =>
        await _context.Professionals
            .Include(p => p.WorkingHours)
            .Where(p => p.ClinicId == clinicId)
            .OrderBy(p => p.FirstName)
            .ToListAsync();

    public async Task AddAsync(Professional professional) =>
        await _context.Professionals.AddAsync(professional);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
