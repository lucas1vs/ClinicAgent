using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class EmailVerificationRepository : IEmailVerificationRepository
{
    private readonly AppDbContext _context;

    public EmailVerificationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<EmailVerification?> GetByIdAsync(Guid emailVerificationId) =>
        await _context.EmailVerifications
            .FirstOrDefaultAsync(v => v.EmailVerificationId == emailVerificationId);

    public async Task AddAsync(EmailVerification verification) =>
        await _context.EmailVerifications.AddAsync(verification);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
