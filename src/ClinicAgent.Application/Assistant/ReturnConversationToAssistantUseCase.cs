using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// A clínica terminou o atendimento humano e devolve a conversa para a IA.
public sealed class ReturnConversationToAssistantUseCase
{
    private readonly IConversationRepository _conversationRepository;

    public ReturnConversationToAssistantUseCase(IConversationRepository conversationRepository)
    {
        _conversationRepository = conversationRepository;
    }

    public async Task ExecuteAsync(Guid clinicId, Guid conversationId)
    {
        var conversation = await _conversationRepository.GetByIdAsync(conversationId);

        // Mesmo erro para conversa de outra clínica, para não revelar que ela existe.
        if (conversation is null || conversation.ClinicId != clinicId)
            throw new KeyNotFoundException("Conversa não encontrada.");

        conversation.ReturnToAssistant();
        await _conversationRepository.SaveChangesAsync();
    }
}
