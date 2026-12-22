using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IConversationRepository
{
    // A conversa é sempre buscada pela clínica e pelo contato da sessão, nunca por um id vindo do cliente.
    Task<Conversation?> GetByClinicAndContactAsync(Guid clinicId, Guid contactId);

    Task<Conversation?> GetByIdAsync(Guid conversationId);

    // Últimas mensagens que entram no contexto do modelo, em ordem cronológica: respostas do assistente e
    // mensagens do paciente já respondidas ou deixadas para a clínica (turnos falhos ou em andamento ficam fora).
    Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count);

    // Últimas mensagens de qualquer tipo, para a equipe da clínica ler.
    Task<IReadOnlyList<ConversationMessage>> ListLastMessagesAsync(Guid conversationId, int count);

    Task<int> GetLastSequenceAsync(Guid conversationId);

    Task<ConversationMessage?> GetMessageByIdAsync(Guid messageId);

    // Última resposta do assistente antes desta posição da conversa.
    Task<ConversationMessage?> GetLastAssistantMessageBeforeAsync(Guid conversationId, int sequence);

    Task<ConversationMessage?> GetPatientMessageByExternalIdAsync(Guid conversationId, string externalMessageId);

    // Resposta do assistente a uma mensagem do paciente.
    Task<ConversationMessage?> GetReplyAsync(Guid patientMessageId);

    // Conversas esperando a clínica, com o contato carregado.
    Task<IReadOnlyList<Conversation>> ListWithHumanAsync(Guid clinicId);

    Task AddAsync(Conversation conversation);

    Task AddMessageAsync(ConversationMessage message);

    // Apaga a conversa, as mensagens e o registro de operações numa transação (exclusão a pedido do paciente).
    Task DeleteAsync(Conversation conversation);

    // Retenção: apaga, numa transação, conversas (de qualquer status) sem mensagens desde antes de cutoffUtc.
    // Devolve quantas.
    Task<int> DeleteInactiveSinceAsync(DateTime cutoffUtc);

    // Lança ConversationConflictException se outra gravação mexeu na mesma conversa ao mesmo tempo.
    Task SaveChangesAsync();

    // Descarta alterações pendentes (depois de uma falha no meio de uma operação), para que nada seja
    // gravado por engano numa SaveChanges seguinte.
    void DiscardPendingChanges();
}
