using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class PrivacyRepository : IPrivacyRepository
{
    private readonly AppDbContext _context;

    public PrivacyRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PrivacyNotice?> GetCurrentNoticeAsync(Guid clinicId) =>
        await _context.PrivacyNotices.FirstOrDefaultAsync(n => n.ClinicId == clinicId && n.SupersededAt == null);

    public async Task<IReadOnlyList<PrivacyNotice>> ListNoticesAsync(Guid clinicId) =>
        await _context.PrivacyNotices
            .AsNoTracking()
            .Where(n => n.ClinicId == clinicId)
            .OrderByDescending(n => n.Version)
            .ToListAsync();

    public async Task PublishAsync(PrivacyNotice? current, PrivacyNotice notice, DateTime nowUtc)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        try
        {
            // Primeiro libera o lugar de "vigente", que o índice único só deixa um aviso ocupar.
            if (current is not null)
            {
                current.Supersede(nowUtc);
                await _context.SaveChangesAsync();
            }

            await _context.PrivacyNotices.AddAsync(notice);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            throw new InvalidOperationException("Outra versão do aviso acabou de ser publicada. Confira e tente de novo.", ex);
        }
    }

    public async Task<IReadOnlyList<PrivacyConsentRequest>> ListRequestsAsync(
        Guid privacyNoticeId, IReadOnlyCollection<Guid> patientIds) =>
        await _context.PrivacyConsentRequests
            .Where(r => r.PrivacyNoticeId == privacyNoticeId && patientIds.Contains(r.PatientId))
            .ToListAsync();

    public async Task<PrivacyConsentRequest?> GetLastRequestAsync(Guid patientId) =>
        await _context.PrivacyConsentRequests
            .AsNoTracking()
            .Include(r => r.Notice)
            .Where(r => r.PatientId == patientId)
            .OrderByDescending(r => r.PresentedAt)
            .ThenByDescending(r => r.Notice.Version)
            .FirstOrDefaultAsync();

    public async Task AddRequestAsync(PrivacyConsentRequest request) =>
        await _context.PrivacyConsentRequests.AddAsync(request);

    public async Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesAsync(
        Guid privacyNoticeId, IReadOnlyCollection<Guid> patientIds) =>
        await _context.PrivacyAcceptances
            .AsNoTracking()
            .Where(a => a.PrivacyNoticeId == privacyNoticeId && patientIds.Contains(a.PatientId))
            .ToListAsync();

    public async Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptancesByEvidenceAsync(Guid messageId) =>
        await _context.PrivacyAcceptances
            .AsNoTracking()
            .Include(a => a.Notice)
            .Where(a => a.EvidenceMessageId == messageId)
            .ToListAsync();

    public async Task<IReadOnlyList<PrivacyRefusal>> ListRefusalsByEvidenceAsync(Guid messageId) =>
        await _context.PrivacyRefusals
            .AsNoTracking()
            .Include(r => r.Notice)
            .Where(r => r.EvidenceMessageId == messageId)
            .ToListAsync();

    public async Task<IReadOnlyList<PrivacyAcceptance>> ListAcceptanceHistoryAsync(Guid patientId) =>
        await _context.PrivacyAcceptances
            .AsNoTracking()
            .Include(a => a.Notice)
            .Include(a => a.Declarant)
            .Where(a => a.PatientId == patientId)
            .ToListAsync();

    public async Task<IReadOnlyList<PrivacyRefusal>> ListRefusalHistoryAsync(Guid patientId) =>
        await _context.PrivacyRefusals
            .AsNoTracking()
            .Include(r => r.Notice)
            .Include(r => r.Declarant)
            .Where(r => r.PatientId == patientId)
            .ToListAsync();

    public async Task AddAcceptanceAsync(PrivacyAcceptance acceptance) =>
        await _context.PrivacyAcceptances.AddAsync(acceptance);

    public async Task AddRefusalAsync(PrivacyRefusal refusal) =>
        await _context.PrivacyRefusals.AddAsync(refusal);

    public async Task<IReadOnlyList<Patient>> ListPatientsWithoutAcceptanceAsync(PrivacyNotice notice, int skip, int take) =>
        await _context.Patients
            .AsNoTracking()
            .Where(p => p.ClinicId == notice.ClinicId && p.IsActive &&
                        !_context.PrivacyAcceptances.Any(a =>
                            a.PatientId == p.PatientId &&
                            a.PrivacyNoticeId == notice.PrivacyNoticeId &&
                            a.NoticeContentHash == notice.ContentHash))
            .OrderBy(p => p.FirstName).ThenBy(p => p.LastName).ThenBy(p => p.PatientId)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

    public async Task<PatientGuardianship?> GetGuardianshipAsync(Guid dependentPatientId) =>
        await _context.PatientGuardianships
            .Include(g => g.Guardian)
            .FirstOrDefaultAsync(g => g.DependentPatientId == dependentPatientId);

    public async Task<IReadOnlyList<PatientGuardianship>> ListGuardianshipsAsync(Guid guardianPatientId) =>
        await _context.PatientGuardianships
            .Where(g => g.GuardianPatientId == guardianPatientId)
            .ToListAsync();

    public async Task AddGuardianshipAsync(PatientGuardianship guardianship) =>
        await _context.PatientGuardianships.AddAsync(guardianship);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
