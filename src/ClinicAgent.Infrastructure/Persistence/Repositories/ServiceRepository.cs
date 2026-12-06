using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ServiceRepository : IServiceRepository
{
    private readonly AppDbContext _context;

    public ServiceRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Service?> GetByIdAsync(Guid serviceId) =>
        await _context.Services.FirstOrDefaultAsync(s => s.ServiceId == serviceId);

    public async Task<IReadOnlyList<Service>> ListByClinicAsync(Guid clinicId, bool onlyActive) =>
        await _context.Services
            .Where(s => s.ClinicId == clinicId && (!onlyActive || s.IsActive))
            .OrderBy(s => s.Name)
            .ToListAsync();

    public async Task AddAsync(Service service) =>
        await _context.Services.AddAsync(service);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
