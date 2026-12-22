using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class PatientContactAuthorizationRepository : IPatientContactAuthorizationRepository
{
    private readonly AppDbContext _context;

    public PatientContactAuthorizationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<bool> IsContactAuthorizedAsync(Guid patientId, Guid contactId) =>
        await _context.PatientContactAuthorizations
            .AnyAsync(a => a.PatientId == patientId &&
                           a.ContactId == contactId &&
                           a.Status == AuthorizationStatus.Authorized);

    public async Task<IReadOnlyList<Patient>> ListAuthorizedPatientsAsync(Guid contactId) =>
        await _context.PatientContactAuthorizations
            .Where(a => a.ContactId == contactId && a.Status == AuthorizationStatus.Authorized)
            .Select(a => a.Patient)
            .ToListAsync();

    public async Task<IReadOnlyList<PatientContactAuthorization>> ListAuthorizationsAsync(Guid contactId) =>
        await _context.PatientContactAuthorizations
            .Include(a => a.Patient)
            .Where(a => a.ContactId == contactId && a.Status == AuthorizationStatus.Authorized)
            .ToListAsync();

    public async Task<bool> SharesOwnContactAsync(Guid guardianPatientId, Guid dependentPatientId) =>
        await _context.PatientContactAuthorizations.AnyAsync(own =>
            own.PatientId == guardianPatientId &&
            own.RequestedByContactId == null &&
            own.Status == AuthorizationStatus.Authorized &&
            _context.PatientContactAuthorizations.Any(d =>
                d.PatientId == dependentPatientId &&
                d.ContactId == own.ContactId &&
                d.Status == AuthorizationStatus.Authorized));

    public async Task AddAsync(PatientContactAuthorization authorization) =>
        await _context.PatientContactAuthorizations.AddAsync(authorization);
}
