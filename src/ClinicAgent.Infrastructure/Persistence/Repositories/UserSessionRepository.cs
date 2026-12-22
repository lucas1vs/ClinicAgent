using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class UserSessionRepository : IUserSessionRepository
{
    private readonly AppDbContext _context;

    public UserSessionRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<UserSession?> GetByIdAsync(Guid sessionId) =>
        await _context.UserSessions.AsNoTracking().FirstOrDefaultAsync(s => s.UserSessionId == sessionId);

    public async Task<RefreshToken?> GetTokenByHashAsync(string tokenHash) =>
        await _context.RefreshTokens
            .Include(t => t.Session)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash);

    public async Task AddAsync(UserSession session) =>
        await _context.UserSessions.AddAsync(session);

    public async Task AddTokenAsync(RefreshToken token) =>
        await _context.RefreshTokens.AddAsync(token);

    // As revogações vão direto ao banco, sem depender do que está carregado na memória.
    public async Task RevokeAsync(Guid sessionId, DateTime nowUtc) =>
        await _context.UserSessions
            .Where(s => s.UserSessionId == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, nowUtc));

    public async Task RevokeAllAsync(Guid userId, Guid? clinicId, DateTime nowUtc, Guid? exceptSessionId = null) =>
        await _context.UserSessions
            .Where(s => s.UserId == userId &&
                        s.RevokedAt == null &&
                        (clinicId == null || s.ClinicId == clinicId) &&
                        (exceptSessionId == null || s.UserSessionId != exceptSessionId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, nowUtc));

    public async Task<bool> TrySaveRotationAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _context.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();

    // Os tokens saem junto, pela exclusão em cascata.
    public async Task<int> DeleteExpiredBeforeAsync(DateTime cutoffUtc) =>
        await _context.UserSessions.Where(s => s.ExpiresAt < cutoffUtc).ExecuteDeleteAsync();
}
