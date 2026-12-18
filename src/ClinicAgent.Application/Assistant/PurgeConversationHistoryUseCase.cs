using ClinicAgent.Application.Abstractions.Persistence;

namespace ClinicAgent.Application.Assistant;

// Retenção: apaga conversas com o assistente sem mensagens há mais de Assistant:HistoryRetentionDays.
// Conversas com a clínica (Human) ficam até a clínica devolver.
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
