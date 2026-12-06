using ClinicAgent.Application.Abstractions.Persistence;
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
}
