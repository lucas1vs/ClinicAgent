using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ConversationRepository : IConversationRepository, IToolExecutionRepository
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

    public async Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count) =>
        await ListLastAsync(
            _context.ConversationMessages.Where(m =>
                m.ConversationId == conversationId &&
                (m.Role == MessageRole.Assistant ||
                 m.TurnStatus == TurnStatus.Answered ||
                 m.TurnStatus == TurnStatus.ForClinic)),
            count);

    public async Task<IReadOnlyList<ConversationMessage>> ListLastMessagesAsync(Guid conversationId, int count) =>
        await ListLastAsync(_context.ConversationMessages.Where(m => m.ConversationId == conversationId), count);

    private static async Task<IReadOnlyList<ConversationMessage>> ListLastAsync(IQueryable<ConversationMessage> query, int count)
    {
        if (count <= 0)
            return [];

        var recent = await query
            .AsNoTracking()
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

    public async Task<ConversationMessage?> GetMessageByIdAsync(Guid messageId) =>
        await _context.ConversationMessages.FirstOrDefaultAsync(m => m.MessageId == messageId);

    public async Task<ConversationMessage?> GetLastAssistantMessageBeforeAsync(Guid conversationId, int sequence) =>
        await _context.ConversationMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.Role == MessageRole.Assistant && m.Sequence < sequence)
            .OrderByDescending(m => m.Sequence)
            .FirstOrDefaultAsync();

    public async Task<ConversationMessage?> GetPatientMessageByExternalIdAsync(Guid conversationId, string externalMessageId) =>
        await _context.ConversationMessages.FirstOrDefaultAsync(m =>
            m.ConversationId == conversationId &&
            m.ExternalMessageId == externalMessageId &&
            m.Role == MessageRole.Patient);

    public async Task<ConversationMessage?> GetReplyAsync(Guid patientMessageId) =>
        await _context.ConversationMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.ReplyToMessageId == patientMessageId);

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

    // Tudo numa transação: se uma etapa falhar, nada é apagado (sem exclusão parcial).
    public async Task DeleteAsync(Conversation conversation)
    {
        var id = conversation.ConversationId;

        await InTransactionAsync(async () =>
        {
            await _context.ToolExecutions.Where(t => t.ConversationId == id).ExecuteDeleteAsync();
            await _context.ConversationMessages.Where(m => m.ConversationId == id).ExecuteDeleteAsync();
            return await _context.Conversations.Where(c => c.ConversationId == id).ExecuteDeleteAsync();
        });

        _context.Entry(conversation).State = EntityState.Detached;
    }

    // Retenção para qualquer status (com o assistente ou com a clínica): conta a partir da última mensagem.
    // Conversa com turno em andamento (ProcessingMessageId preenchido) nunca é apagada, por mais antigo
    // que seja o turno: ele é verificado e fechado na próxima mensagem da conversa.
    public async Task<int> DeleteInactiveSinceAsync(DateTime cutoffUtc)
    {
        var ids = _context.Conversations
            .Where(c => c.LastMessageAt < cutoffUtc && c.ProcessingMessageId == null)
            .Select(c => c.ConversationId);

        return await InTransactionAsync(async () =>
        {
            await _context.ToolExecutions.Where(t => ids.Contains(t.ConversationId)).ExecuteDeleteAsync();
            await _context.ConversationMessages.Where(m => ids.Contains(m.ConversationId)).ExecuteDeleteAsync();
            return await _context.Conversations.Where(c => ids.Contains(c.ConversationId)).ExecuteDeleteAsync();
        });
    }

    private async Task<int> InTransactionAsync(Func<Task<int>> work)
    {
        // Já dentro de uma transação de quem chamou: participa dela.
        if (_context.Database.CurrentTransaction is not null)
            return await work();

        await using var transaction = await _context.Database.BeginTransactionAsync();
        var result = await work();
        await transaction.CommitAsync();
        return result;
    }

    public async Task<ToolExecution?> GetByKeyAsync(string idempotencyKey) =>
        await _context.ToolExecutions.FirstOrDefaultAsync(t => t.IdempotencyKey == idempotencyKey);

    public async Task<IReadOnlyList<ToolExecution>> ListByPatientMessageAsync(Guid patientMessageId) =>
        await _context.ToolExecutions
            .Where(t => t.PatientMessageId == patientMessageId)
            .OrderBy(t => t.StartedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<ToolExecution>> ListStartedAsync(Guid conversationId) =>
        await _context.ToolExecutions
            .Where(t => t.ConversationId == conversationId && t.Status == ToolExecutionStatus.Started)
            .OrderBy(t => t.StartedAt)
            .ToListAsync();

    public async Task AddAsync(ToolExecution execution) =>
        await _context.ToolExecutions.AddAsync(execution);

    public async Task SaveChangesAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Outra requisição alterou a conversa depois que esta a leu.
            throw new ConversationConflictException(ex);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Duas mensagens ou operações iguais ao mesmo tempo.
            throw new ConversationConflictException(ex);
        }
    }

    public void DiscardPendingChanges() => _context.ChangeTracker.Clear();
}
