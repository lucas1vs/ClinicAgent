using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// Retenção: apaga conversas sem mensagens há mais de Assistant:HistoryRetentionDays (padrão 180), com
// mensagens e registro de operações. Vale também para conversas com a clínica (Human): como a clínica não é
// notificada, uma conversa esquecida não pode guardar dados pessoais para sempre.
public sealed class PurgeConversationHistoryUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;

    public PurgeConversationHistoryUseCase(
        IConversationRepository conversationRepository, AssistantOptions options, TimeProvider timeProvider)
    {
        _conversationRepository = conversationRepository;
        _options = options;
        _timeProvider = timeProvider;
    }

    public async Task<int> ExecuteAsync()
    {
        if (_options.HistoryRetentionDays <= 0)
            return 0;

        var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddDays(-_options.HistoryRetentionDays);
        return await _conversationRepository.DeleteInactiveSinceAsync(cutoff);
    }
}
