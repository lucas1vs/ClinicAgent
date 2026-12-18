using System.Reflection;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Application.Assistant;

public sealed record ChatMessageResult(
    Guid ConversationId,
    ConversationStatus Status,
    string? Reply,
    bool HandedOffNow,
    bool Duplicate);

// Uma mensagem do paciente: busca a conversa da sessão, manda o histórico recente para o modelo com as
// ferramentas da sessão, e grava a mensagem e a resposta juntas no fim.
// - A identidade vem só da AssistantSession (servidor). O histórico é só contexto, nunca autorização.
// - Só as mensagens visíveis ao paciente são gravadas; chamadas de ferramentas não.
// - Se o modelo falhar, nada é gravado (AssistantUnavailableException -> 503).
// - Com a conversa na clínica (Human), a mensagem é gravada e o modelo não é chamado.
public sealed class HandleChatMessageUseCase
{
    public const string FallbackReply = "Desculpe, não consegui responder agora. Pode repetir, por favor?";
    public const string HandoffReply = "Vou passar sua conversa para a equipe da clínica, que vai responder por aqui.";

    // Ferramentas de agenda oferecidas ao modelo, em lista explícita.
    private static readonly string[] SchedulingToolNames =
    [
        nameof(SchedulingTools.ListarServicosAsync),
        nameof(SchedulingTools.ListarProfissionaisAsync),
        nameof(SchedulingTools.ListarPacientesAsync),
        nameof(SchedulingTools.ListarMinhasConsultasAsync),
        nameof(SchedulingTools.ListarHorariosLivresAsync),
        nameof(SchedulingTools.MarcarConsultaAsync),
        nameof(SchedulingTools.ConfirmarConsultaAsync),
        nameof(SchedulingTools.RemarcarConsultaAsync),
        nameof(SchedulingTools.CancelarConsultaAsync)
    ];

    private readonly IChatClient _chatClient;
    private readonly IConversationRepository _conversationRepository;
    private readonly IClinicRepository _clinicRepository;
    private readonly SchedulingToolsFactory _toolsFactory;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;

    public HandleChatMessageUseCase(
        IChatClient chatClient,
        IConversationRepository conversationRepository,
        IClinicRepository clinicRepository,
        SchedulingToolsFactory toolsFactory,
        AssistantOptions options,
        TimeProvider timeProvider)
    {
        _chatClient = chatClient;
        _conversationRepository = conversationRepository;
        _clinicRepository = clinicRepository;
        _toolsFactory = toolsFactory;
        _options = options;
        _timeProvider = timeProvider;
    }

    public async Task<ChatMessageResult> ExecuteAsync(
        AssistantSession session,
        string message,
        string? externalMessageId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("A mensagem não pode ser vazia.");

        message = message.Trim();

        if (message.Length > _options.MaxPatientMessageLength)
            throw new ArgumentException($"A mensagem pode ter no máximo {_options.MaxPatientMessageLength} caracteres.");

        if (externalMessageId is { Length: > ConversationMessage.MaxExternalIdLength })
            throw new ArgumentException($"O id da mensagem pode ter no máximo {ConversationMessage.MaxExternalIdLength} caracteres.");

        var patientText = CpfRedactor.Redact(message);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        var conversation = await _conversationRepository.GetByClinicAndContactAsync(session.ClinicId, session.ContactId);
        var isNew = conversation is null;
        conversation ??= new Conversation(session.ClinicId, session.ContactId, nowUtc);

        // Mesma mensagem repetida (reenvio do cliente ou do canal): devolve o que já foi respondido.
        if (!isNew && !string.IsNullOrWhiteSpace(externalMessageId))
        {
            var existing = await _conversationRepository.GetByExternalIdAsync(conversation.ConversationId, externalMessageId.Trim());

            if (existing is not null)
            {
                var previousReply = await _conversationRepository.GetBySequenceAsync(conversation.ConversationId, existing.Sequence + 1);
                var reply = previousReply?.Role == MessageRole.Assistant ? previousReply.Content : null;
                return new ChatMessageResult(conversation.ConversationId, conversation.Status, reply, false, true);
            }
        }

        // Conversa com a clínica: guarda a mensagem para a equipe e não chama o modelo.
        if (conversation.IsWithHuman)
        {
            await SaveAsync(conversation, isNew, nowUtc, (MessageRole.Patient, patientText, externalMessageId));
            return new ChatMessageResult(conversation.ConversationId, conversation.Status, null, false, false);
        }

        var clinic = await _clinicRepository.GetByIdAsync(session.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var history = isNew
            ? []
            : await _conversationRepository.ListRecentMessagesAsync(conversation.ConversationId, _options.MaxHistoryMessages);

        var messages = new List<ChatMessage> { new(ChatRole.System, AssistantPrompt.Build(clinic, nowUtc)) };
        messages.AddRange(history.Select(m =>
            new ChatMessage(m.Role == MessageRole.Patient ? ChatRole.User : ChatRole.Assistant, m.Content)));
        messages.Add(new ChatMessage(ChatRole.User, patientText));

        var handoff = new HandoffTool(conversation, _timeProvider);
        var options = new ChatOptions { Tools = CreateTools(session, handoff) };

        ChatResponse response;

        try
        {
            response = await _chatClient.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AssistantUnavailableException("O assistente está indisponível no momento. Tente de novo em instantes.", ex);
        }

        var replyText = response.Text?.Trim();

        if (string.IsNullOrWhiteSpace(replyText))
            replyText = handoff.HandedOff ? HandoffReply : FallbackReply;

        if (replyText.Length > ConversationMessage.MaxContentLength)
            replyText = replyText[..ConversationMessage.MaxContentLength];

        replyText = CpfRedactor.Redact(replyText);

        await SaveAsync(
            conversation,
            isNew,
            _timeProvider.GetUtcNow().UtcDateTime,
            (MessageRole.Patient, patientText, externalMessageId),
            (MessageRole.Assistant, replyText, null));

        return new ChatMessageResult(conversation.ConversationId, conversation.Status, replyText, handoff.HandedOff, false);
    }

    private List<AITool> CreateTools(AssistantSession session, HandoffTool handoff)
    {
        var schedulingTools = _toolsFactory.Create(session);

        var tools = SchedulingToolNames
            .Select(name => (AITool)AIFunctionFactory.Create(
                typeof(SchedulingTools).GetMethod(name, BindingFlags.Public | BindingFlags.Instance)!,
                schedulingTools))
            .ToList();

        tools.Add(AIFunctionFactory.Create(
            typeof(HandoffTool).GetMethod(nameof(HandoffTool.EncaminharParaClinica))!,
            handoff));

        return tools;
    }

    // Grava as mensagens novas numa única SaveChanges, com posições seguidas.
    private async Task SaveAsync(
        Conversation conversation,
        bool isNew,
        DateTime nowUtc,
        params (MessageRole Role, string Content, string? ExternalId)[] newMessages)
    {
        if (isNew)
            await _conversationRepository.AddAsync(conversation);

        var sequence = isNew ? 0 : await _conversationRepository.GetLastSequenceAsync(conversation.ConversationId);

        foreach (var (role, content, externalId) in newMessages)
        {
            await _conversationRepository.AddMessageAsync(
                new ConversationMessage(conversation.ConversationId, ++sequence, role, content, nowUtc, externalId));
        }

        conversation.Touch(nowUtc);
        await _conversationRepository.SaveChangesAsync();
    }
}
