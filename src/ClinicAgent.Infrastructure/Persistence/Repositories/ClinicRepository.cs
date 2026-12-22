using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ClinicRepository : IClinicRepository
{
    private readonly AppDbContext _context;

    public ClinicRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Clinic?> GetByIdAsync(Guid clinicId) =>
        await _context.Clinics.FirstOrDefaultAsync(c => c.ClinicId == clinicId);

    public async Task<Clinic?> GetByPhoneNumberAsync(string phoneNumber) =>
        await _context.Clinics.FirstOrDefaultAsync(c => c.PhoneNumber == phoneNumber);

    public async Task AddAsync(Clinic clinic) =>
        await _context.Clinics.AddAsync(clinic);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
