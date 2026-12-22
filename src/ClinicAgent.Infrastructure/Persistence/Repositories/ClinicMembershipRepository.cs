using System.Data;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ClinicMembershipRepository : IClinicMembershipRepository
{
    private const string ConflictMessage = "Outra alteração aconteceu ao mesmo tempo. Tente de novo.";

    private readonly AppDbContext _context;

    public ClinicMembershipRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ClinicMembership?> GetAsync(Guid userId, Guid clinicId) =>
        await _context.ClinicMemberships.FirstOrDefaultAsync(m => m.UserId == userId && m.ClinicId == clinicId);

    // IgnoreQueryFilters: roda no login e na validação do token, antes de existir clínica ativa.
    public async Task<ClinicMembership?> GetUsableAsync(Guid userId, Guid clinicId) =>
        await _context.ClinicMemberships
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(m =>
                m.UserId == userId &&
                m.ClinicId == clinicId &&
                m.IsActive &&
                _context.Users.Any(u => u.Id == userId && u.IsActive) &&
                _context.Clinics.Any(c => c.ClinicId == clinicId && c.IsActive));

    public async Task<IReadOnlyList<ClinicUser>> ListByClinicAsync(Guid clinicId) =>
        await _context.ClinicMemberships
            .Where(m => m.ClinicId == clinicId)
            .Join(_context.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .OrderBy(x => x.u.FullName)
            .Select(x => new ClinicUser(x.u.Id, x.u.Email!, x.u.FullName, x.m.Role, x.m.IsActive, x.m.CreatedAt))
            .ToListAsync();

    public async Task<bool> HasActiveAdminAsync(Guid clinicId, Guid? exceptUserId = null) =>
        await _context.ClinicMemberships.AnyAsync(m =>
            m.ClinicId == clinicId &&
            m.IsActive &&
            m.Role == ClinicRole.ClinicAdmin &&
            (exceptUserId == null || m.UserId != exceptUserId) &&
            _context.Users.Any(u => u.Id == m.UserId && u.IsActive));

    public async Task AddAsync(ClinicMembership membership) =>
        await _context.ClinicMemberships.AddAsync(membership);

    public async Task SaveChangesAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (IsConflict(exception))
        {
            throw new InvalidOperationException(ConflictMessage, exception);
        }
    }

    public async Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> work)
    {
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var result = await work();
            await transaction.CommitAsync();
            return result;
        }
        catch (Exception exception) when (IsConflict(exception))
        {
            throw new InvalidOperationException(ConflictMessage, exception);
        }
    }

    // SQL Server: 1205 (deadlock entre duas transações) e 2601/2627 (índice único).
    // SQLite (testes): "UNIQUE constraint failed".
    private static bool IsConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 1205 or 2601 or 2627 } ||
                current.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
