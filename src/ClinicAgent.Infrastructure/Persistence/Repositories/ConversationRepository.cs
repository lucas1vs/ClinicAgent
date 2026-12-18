using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ConversationRepository : IConversationRepository
{
    private readonly AppDbContext _context;

    public ConversationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Conversation?> GetByClinicAndContactAsync(Guid clinicId, Guid contactId) =>
        await _context.Conversations.FirstOrDefaultAsync(c => c.ClinicId == clinicId && c.ContactId == contactId);

    public async Task<Conversation?> GetByIdAsync(Guid conversationId) =>
        await _context.Conversations.FirstOrDefaultAsync(c => c.ConversationId == conversationId);

    public async Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count)
    {
        if (count <= 0)
            return [];

        var recent = await _context.ConversationMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.Sequence)
            .Take(count)
            .ToListAsync();

        recent.Reverse();
        return recent;
    }

    public async Task<int> GetLastSequenceAsync(Guid conversationId) =>
        await _context.ConversationMessages
            .Where(m => m.ConversationId == conversationId)
            .MaxAsync(m => (int?)m.Sequence) ?? 0;

    public async Task<ConversationMessage?> GetByExternalIdAsync(Guid conversationId, string externalMessageId) =>
        await _context.ConversationMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.ExternalMessageId == externalMessageId);

    public async Task<ConversationMessage?> GetBySequenceAsync(Guid conversationId, int sequence) =>
        await _context.ConversationMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.Sequence == sequence);

    public async Task<IReadOnlyList<Conversation>> ListWithHumanAsync(Guid clinicId) =>
        await _context.Conversations
            .AsNoTracking()
            .Include(c => c.Contact)
            .Where(c => c.ClinicId == clinicId && c.Status == ConversationStatus.Human)
            .OrderBy(c => c.HandedOffAt)
            .ToListAsync();

    public async Task AddAsync(Conversation conversation) =>
        await _context.Conversations.AddAsync(conversation);

    public async Task AddMessageAsync(ConversationMessage message) =>
        await _context.ConversationMessages.AddAsync(message);

    public async Task SaveChangesAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Duas mensagens da mesma conversa (ou a primeira mensagem duas vezes) ao mesmo tempo.
            throw new ConversationConflictException(ex);
        }
    }

    // SQL Server: 2601/2627. SQLite (testes): "UNIQUE constraint failed".
    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } ||
        ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true;
}
