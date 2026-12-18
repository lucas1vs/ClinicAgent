using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// Exclusão do histórico a pedido do paciente (LGPD). Apaga a conversa, as mensagens e o registro de
// operações. As consultas em si não são apagadas (são registros da clínica).
public sealed class DeleteConversationUseCase
{
    private readonly IConversationRepository _conversationRepository;

    public DeleteConversationUseCase(IConversationRepository conversationRepository)
    {
        _conversationRepository = conversationRepository;
    }

    public async Task ExecuteAsync(Guid clinicId, Guid conversationId)
    {
        var conversation = await _conversationRepository.GetByIdAsync(conversationId);

        if (conversation is null || conversation.ClinicId != clinicId)
            throw new KeyNotFoundException("Conversa não encontrada.");

        await _conversationRepository.DeleteAsync(conversation);
    }
}
