using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// Roda uma ação uma vez, logo antes de o caso de uso reservar a conversa (depois de ler o estado):
// simula outra requisição que chegou no mesmo instante.
public sealed class BeforeClaimRepository(IConversationRepository inner, Func<Task> otherRequest) : IConversationRepository
{
    private bool _done;

    public async Task<int> GetLastSequenceAsync(Guid conversationId)
    {
        if (!_done)
        {
            _done = true;
            await otherRequest();
        }

        return await inner.GetLastSequenceAsync(conversationId);
    }

    public Task<Conversation?> GetByClinicAndContactAsync(Guid clinicId, Guid contactId) => inner.GetByClinicAndContactAsync(clinicId, contactId);
    public Task<Conversation?> GetByIdAsync(Guid conversationId) => inner.GetByIdAsync(conversationId);
    public Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count) => inner.ListRecentMessagesAsync(conversationId, count);
    public Task<IReadOnlyList<ConversationMessage>> ListLastMessagesAsync(Guid conversationId, int count) => inner.ListLastMessagesAsync(conversationId, count);
    public Task<ConversationMessage?> GetMessageByIdAsync(Guid messageId) => inner.GetMessageByIdAsync(messageId);
    public Task<ConversationMessage?> GetLastAssistantMessageBeforeAsync(Guid conversationId, int sequence) => inner.GetLastAssistantMessageBeforeAsync(conversationId, sequence);
    public Task<ConversationMessage?> GetPatientMessageByExternalIdAsync(Guid conversationId, string externalMessageId) => inner.GetPatientMessageByExternalIdAsync(conversationId, externalMessageId);
    public Task<ConversationMessage?> GetReplyAsync(Guid patientMessageId) => inner.GetReplyAsync(patientMessageId);
    public Task<IReadOnlyList<Conversation>> ListWithHumanAsync(Guid clinicId) => inner.ListWithHumanAsync(clinicId);
    public Task AddAsync(Conversation conversation) => inner.AddAsync(conversation);
    public Task AddMessageAsync(ConversationMessage message) => inner.AddMessageAsync(message);
    public Task DeleteAsync(Conversation conversation) => inner.DeleteAsync(conversation);
    public Task<int> DeleteInactiveSinceAsync(DateTime cutoffUtc) => inner.DeleteInactiveSinceAsync(cutoffUtc);
    public Task SaveChangesAsync() => inner.SaveChangesAsync();
    public void DiscardPendingChanges() => inner.DiscardPendingChanges();
}

// Falha em chamadas específicas de SaveChangesAsync (contando a partir de 1): simula a queda da aplicação
// ou do banco entre a operação e a gravação do registro.
public sealed class FailingExecutionRepository(IToolExecutionRepository inner, params int[] failOnSave) : IToolExecutionRepository
{
    private int _saves;

    public async Task SaveChangesAsync()
    {
        _saves++;

        if (failOnSave.Contains(_saves))
            throw new TimeoutException("Banco não respondeu (teste).");

        await inner.SaveChangesAsync();
    }

    public Task<ToolExecution?> GetByKeyAsync(string idempotencyKey) => inner.GetByKeyAsync(idempotencyKey);
    public Task<IReadOnlyList<ToolExecution>> ListByPatientMessageAsync(Guid patientMessageId) => inner.ListByPatientMessageAsync(patientMessageId);
    public Task<IReadOnlyList<ToolExecution>> ListStartedAsync(Guid conversationId) => inner.ListStartedAsync(conversationId);
    public Task AddAsync(ToolExecution execution) => inner.AddAsync(execution);
}
