using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IConversationRepository
{
    // A conversa é sempre buscada pela clínica e pelo contato da sessão, nunca por um id vindo do cliente.
    Task<Conversation?> GetByClinicAndContactAsync(Guid clinicId, Guid contactId);

    Task<Conversation?> GetByIdAsync(Guid conversationId);

    // Últimas mensagens da conversa, em ordem cronológica.
    Task<IReadOnlyList<ConversationMessage>> ListRecentMessagesAsync(Guid conversationId, int count);

    Task<int> GetLastSequenceAsync(Guid conversationId);

    Task<ConversationMessage?> GetByExternalIdAsync(Guid conversationId, string externalMessageId);

    Task<ConversationMessage?> GetBySequenceAsync(Guid conversationId, int sequence);

    // Conversas esperando a clínica, com o contato carregado.
    Task<IReadOnlyList<Conversation>> ListWithHumanAsync(Guid clinicId);

    Task AddAsync(Conversation conversation);

    Task AddMessageAsync(ConversationMessage message);

    // Lança ConversationConflictException se outra gravação ocupou a mesma posição ao mesmo tempo.
    Task SaveChangesAsync();
}
