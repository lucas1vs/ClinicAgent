using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// A clínica terminou o atendimento humano e devolve a conversa para a IA. Grava quem devolveu e quando.
public sealed class ReturnConversationToAssistantUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly TimeProvider _timeProvider;

    public ReturnConversationToAssistantUseCase(IConversationRepository conversationRepository, TimeProvider timeProvider)
    {
        _conversationRepository = conversationRepository;
        _timeProvider = timeProvider;
    }

    public async Task ExecuteAsync(Guid clinicId, Guid conversationId, string returnedBy)
    {
        if (string.IsNullOrWhiteSpace(returnedBy))
            throw new ArgumentException("Informe quem está devolvendo a conversa.");

        var conversation = await _conversationRepository.GetByIdAsync(conversationId);

        // Mesmo erro para conversa de outra clínica, para não revelar que ela existe.
        if (conversation is null || conversation.ClinicId != clinicId)
            throw new KeyNotFoundException("Conversa não encontrada.");

        conversation.ReturnToAssistant(returnedBy, _timeProvider.GetUtcNow().UtcDateTime);
        await _conversationRepository.SaveChangesAsync();
    }
}
