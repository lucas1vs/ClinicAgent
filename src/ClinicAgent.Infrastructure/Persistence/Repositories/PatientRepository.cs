using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class PatientRepository : IPatientRepository
{
    private readonly AppDbContext _context;

    public PatientRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Patient?> GetByIdAsync(Guid patientId) =>
        await _context.Patients.FirstOrDefaultAsync(p => p.PatientId == patientId);

    public async Task<Patient?> GetByCpfHmacAsync(Guid clinicId, string cpfHmac) =>
        await _context.Patients.FirstOrDefaultAsync(p => p.ClinicId == clinicId && p.CpfHmac == cpfHmac);

    public async Task AddAsync(Patient patient) =>
        await _context.Patients.AddAsync(patient);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
