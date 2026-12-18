using System.Reflection;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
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

// Uma mensagem do paciente (um "turno"). Ver docs/assistente.md.
// - A identidade vem só da AssistantSession (servidor). O histórico é só contexto, nunca autorização.
// - CPF, e-mail e telefone são removidos antes de gravar e antes de mandar ao modelo.
// - A mensagem do paciente é gravada primeiro (turno Processing), com o controle de concorrência da
//   conversa: duas mensagens ao mesmo tempo na mesma conversa não passam juntas (409).
// - O mesmo messageId devolve a resposta já dada; com outro conteúdo, é recusado (409).
// - Operações que alteram dados passam pelo ToolExecutionGuard (registro antes, idempotência, verificação).
// - Conversa com a clínica (Human): a mensagem é gravada e nem o modelo nem as ferramentas rodam.
// - Pedido de pessoa, urgência, reclamação ou exclusão de dados: vai para a clínica sem passar pelo modelo.
// - Modelo falhou: com operação concluída, responde pelo resultado gravado; sem operação, 503 e o turno
//   fica Failed (pode ser tentado de novo com o mesmo messageId).
public sealed class HandleChatMessageUseCase
{
    public const string FallbackReply = "Desculpe, não consegui responder agora. Pode repetir, por favor?";
    public const string HandoffReply = "Vou passar sua conversa para a equipe da clínica, que vai responder por aqui.";
    public const string UrgentReply =
        "Isso precisa ser avaliado pela equipe da clínica, e já passei sua conversa para ela. " +
        "Se for uma emergência, ligue 192 ou procure um pronto-socorro agora.";
    public const string UnknownOutcomeReply =
        "Tive um problema técnico e não consegui confirmar se a sua solicitação foi concluída. " +
        "Não vou repetir nada automaticamente: passei sua conversa para a equipe da clínica, que vai verificar e responder por aqui.";
    public const string UnknownOutcomeReason = "Operação com resultado desconhecido";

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
    private readonly IConversationRepository _conversations;
    private readonly IToolExecutionRepository _executions;
    private readonly IClinicRepository _clinicRepository;
    private readonly SchedulingToolsFactory _toolsFactory;
    private readonly ToolExecutionReconciler _reconciler;
    private readonly IMessageFingerprint _fingerprint;
    private readonly AssistantOptions _options;
    private readonly TimeProvider _timeProvider;

    public HandleChatMessageUseCase(
        IChatClient chatClient,
        IConversationRepository conversations,
        IToolExecutionRepository executions,
        IClinicRepository clinicRepository,
        SchedulingToolsFactory toolsFactory,
        ToolExecutionReconciler reconciler,
        IMessageFingerprint fingerprint,
        AssistantOptions options,
        TimeProvider timeProvider)
    {
        _chatClient = chatClient;
        _conversations = conversations;
        _executions = executions;
        _clinicRepository = clinicRepository;
        _toolsFactory = toolsFactory;
        _reconciler = reconciler;
        _fingerprint = fingerprint;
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
        externalMessageId = string.IsNullOrWhiteSpace(externalMessageId) ? null : externalMessageId.Trim();

        if (message.Length > _options.MaxPatientMessageLength)
            throw new ArgumentException($"A mensagem pode ter no máximo {_options.MaxPatientMessageLength} caracteres.");

        if (externalMessageId is { Length: > ConversationMessage.MaxExternalIdLength })
            throw new ArgumentException($"O id da mensagem pode ter no máximo {ConversationMessage.MaxExternalIdLength} caracteres.");

        var fingerprint = _fingerprint.Compute(message);
        var nowUtc = Now();

        var conversation = await _conversations.GetByClinicAndContactAsync(session.ClinicId, session.ContactId);
        var isNew = conversation is null;
        conversation ??= new Conversation(session.ClinicId, session.ContactId, nowUtc);

        ConversationMessage? turn = null;

        if (!isNew && externalMessageId is not null)
        {
            var existing = await _conversations.GetPatientMessageByExternalIdAsync(conversation.ConversationId, externalMessageId);

            if (existing is not null)
            {
                if (existing.ContentFingerprint != fingerprint)
                    throw new ConversationConflictException("Este id de mensagem já foi usado com outro conteúdo.");

                var duplicate = await TryAnswerDuplicateAsync(conversation, existing, nowUtc);

                if (duplicate is not null)
                    return duplicate;

                turn = existing; // turno falho ou parado: retoma o mesmo, sem duplicar a mensagem
            }
        }

        if (!isNew)
        {
            if (conversation.IsProcessing(nowUtc, _options.TurnLease))
                throw new ConversationConflictException(ConversationConflictException.ConcurrentMessage);

            var recovered = await CloseStaleTurnAsync(conversation, turn, nowUtc);

            if (recovered is not null)
                return recovered;
        }

        var lastSequence = isNew ? 0 : await _conversations.GetLastSequenceAsync(conversation.ConversationId);

        if (isNew)
            await _conversations.AddAsync(conversation);

        if (turn is null)
        {
            turn = new ConversationMessage(
                conversation.ConversationId, ++lastSequence, MessageRole.Patient,
                PersonalDataRedactor.Redact(message), nowUtc, externalMessageId, fingerprint);
            await _conversations.AddMessageAsync(turn);
        }
        else
        {
            if (turn.Sequence != lastSequence)
                throw new ConversationConflictException(
                    "Esta mensagem falhou e a conversa já tem mensagens mais novas. Envie de novo como uma nova mensagem.");

            turn.SetTurnStatus(TurnStatus.Processing);
        }

        conversation.StartProcessing(turn.MessageId, nowUtc);

        // Conversa com a clínica: guarda para a equipe; nada automático.
        if (conversation.IsWithHuman)
        {
            turn.SetTurnStatus(TurnStatus.ForClinic);
            conversation.FinishProcessing(nowUtc);
            await _conversations.SaveChangesAsync();
            return new ChatMessageResult(conversation.ConversationId, conversation.Status, null, false, false);
        }

        // Regra no código: casos óbvios vão para a clínica sem passar pelo modelo.
        if (HandoffDetector.Detect(turn.Content) is { } detection)
        {
            conversation.HandOffToHuman(detection.Reason, nowUtc);
            var text = detection.Urgent ? UrgentReply : HandoffReply;
            await FinishTurnAsync(conversation, turn, text, ++lastSequence, nowUtc);
            return new ChatMessageResult(conversation.ConversationId, conversation.Status, text, true, false);
        }

        // Grava a mensagem e reserva a conversa antes de chamar o modelo.
        await _conversations.SaveChangesAsync();

        return await RunModelAsync(session, conversation, turn, cancellationToken);
    }

    private async Task<ChatMessageResult> RunModelAsync(
        AssistantSession session,
        Conversation conversation,
        ConversationMessage turn,
        CancellationToken cancellationToken)
    {
        var clinic = await _clinicRepository.GetByIdAsync(session.ClinicId)
            ?? throw new KeyNotFoundException("Clínica não encontrada.");

        var history = await _conversations.ListRecentMessagesAsync(conversation.ConversationId, _options.MaxHistoryMessages);

        var messages = new List<ChatMessage> { new(ChatRole.System, AssistantPrompt.Build(clinic, Now())) };
        messages.AddRange(history.Select(m =>
            new ChatMessage(m.Role == MessageRole.Patient ? ChatRole.User : ChatRole.Assistant, m.Content)));
        messages.Add(new ChatMessage(ChatRole.User, turn.Content));

        var schedulingTools = _toolsFactory.Create(session);
        var handoff = new HandoffTool(conversation, _timeProvider);
        var guard = new ToolExecutionGuard(
            conversation, turn.MessageId, schedulingTools, _executions, _conversations, _reconciler, _timeProvider);
        var options = new ChatOptions { Tools = CreateTools(schedulingTools, handoff, guard) };

        ChatResponse? response = null;
        Exception? modelError = null;

        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.ModelTimeoutSeconds));

            try
            {
                response = await _chatClient.GetResponseAsync(messages, options, timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelado por quem chamou: o turno fica Processing e é verificado quando o prazo passar.
                throw;
            }
            catch (Exception exception)
            {
                modelError = exception;
            }
        }

        // Depois de uma falha no meio de uma operação, o que estava na memória foi descartado: recarrega.
        if (guard.ChangesDiscarded)
        {
            conversation = await _conversations.GetByIdAsync(conversation.ConversationId)
                ?? throw new ConversationConflictException("A conversa não foi encontrada ao finalizar a resposta.", modelError);
            turn = await _conversations.GetMessageByIdAsync(turn.MessageId)
                ?? throw new ConversationConflictException("A mensagem não foi encontrada ao finalizar a resposta.", modelError);

            if (handoff.HandedOff)
                conversation.HandOffToHuman(handoff.Reason!, Now());
        }

        // Só o que foi gravado como concluído conta.
        var executions = await _executions.ListByPatientMessageAsync(turn.MessageId);
        var recovery = RecoveryReply.Build(executions);
        var nextSequence = await _conversations.GetLastSequenceAsync(conversation.ConversationId) + 1;

        string reply;

        if (guard.HasUnknownOutcome)
        {
            conversation.HandOffToHuman(UnknownOutcomeReason, Now());
            reply = Join(recovery, UnknownOutcomeReply);
        }
        else if (conversation.IsWithHuman)
        {
            // Encaminhado nesta resposta: o fluxo automático para aqui, com texto fixo.
            reply = Join(recovery, HandoffReply);
        }
        else if (modelError is not null)
        {
            if (recovery is null)
            {
                turn.SetTurnStatus(TurnStatus.Failed);
                conversation.FinishProcessing(Now());
                await _conversations.SaveChangesAsync();

                throw new AssistantUnavailableException(
                    "O assistente está indisponível no momento. Tente de novo em instantes.", modelError);
            }

            reply = recovery;
        }
        else
        {
            reply = response?.Text?.Trim() is { Length: > 0 } text ? text : FallbackReply;
        }

        if (reply.Length > ConversationMessage.MaxContentLength)
            reply = reply[..ConversationMessage.MaxContentLength];

        reply = PersonalDataRedactor.Redact(reply);

        await FinishTurnAsync(conversation, turn, reply, nextSequence, Now());

        return new ChatMessageResult(
            conversation.ConversationId, conversation.Status, reply, conversation.IsWithHuman, false);
    }

    // Mesmo messageId de uma mensagem já tratada: devolve o que já foi respondido.
    private async Task<ChatMessageResult?> TryAnswerDuplicateAsync(
        Conversation conversation, ConversationMessage existing, DateTime nowUtc)
    {
        switch (existing.TurnStatus)
        {
            case TurnStatus.Answered:
                var reply = await _conversations.GetReplyAsync(existing.MessageId);
                return new ChatMessageResult(conversation.ConversationId, conversation.Status, reply?.Content, false, true);

            case TurnStatus.ForClinic:
                return new ChatMessageResult(conversation.ConversationId, conversation.Status, null, false, true);

            case TurnStatus.Processing when conversation.IsProcessing(nowUtc, _options.TurnLease):
                throw new ConversationConflictException("Esta mensagem ainda está sendo processada. Tente de novo em instantes.");

            default:
                return null;
        }
    }

    // Turno anterior que passou do prazo sem terminar (a requisição caiu). Verifica o estado real das
    // operações que ficaram em Started e fecha o turno:
    // - alguma operação sem conclusão: conversa para a clínica;
    // - alguma operação concluída: responde aquele turno com o resultado gravado;
    // - nada feito: o turno vira Failed.
    // Se o turno parado é o mesmo que está sendo reenviado (retryTurn) e foi respondido aqui, devolve a resposta.
    private async Task<ChatMessageResult?> CloseStaleTurnAsync(
        Conversation conversation, ConversationMessage? retryTurn, DateTime nowUtc)
    {
        var started = await _executions.ListStartedAsync(conversation.ConversationId);

        foreach (var execution in started)
            await _reconciler.ReconcileAsync(execution, conversation.ClinicId, "Turno interrompido");

        var staleId = conversation.ProcessingMessageId ?? (retryTurn?.TurnStatus == TurnStatus.Processing ? retryTurn.MessageId : null);

        if (staleId is null)
        {
            if (started.Count > 0)
                await _executions.SaveChangesAsync();

            return null;
        }

        var stale = await _conversations.GetMessageByIdAsync(staleId.Value);

        if (stale is null)
        {
            conversation.FinishProcessing(nowUtc);
            await _conversations.SaveChangesAsync();
            return null;
        }

        var executions = await _executions.ListByPatientMessageAsync(stale.MessageId);
        var recovery = RecoveryReply.Build(executions);
        string? reply = null;

        if (executions.Any(e => e.Status == ToolExecutionStatus.Unknown))
        {
            conversation.HandOffToHuman(UnknownOutcomeReason, nowUtc);
            reply = Join(recovery, UnknownOutcomeReply);
        }
        else if (recovery is not null)
        {
            reply = recovery;
        }

        if (reply is null)
        {
            stale.SetTurnStatus(TurnStatus.Failed);
            conversation.FinishProcessing(nowUtc);
            await _conversations.SaveChangesAsync();
            return null;
        }

        var sequence = await _conversations.GetLastSequenceAsync(conversation.ConversationId) + 1;
        await FinishTurnAsync(conversation, stale, PersonalDataRedactor.Redact(reply), sequence, nowUtc);

        if (retryTurn?.MessageId == stale.MessageId)
            return new ChatMessageResult(conversation.ConversationId, conversation.Status, reply, conversation.IsWithHuman, false);

        // A conversa foi para a clínica: a nova mensagem também fica para a equipe (tratada no fluxo normal).
        return null;
    }

    private async Task FinishTurnAsync(
        Conversation conversation, ConversationMessage turn, string reply, int sequence, DateTime nowUtc)
    {
        await _conversations.AddMessageAsync(new ConversationMessage(
            conversation.ConversationId, sequence, MessageRole.Assistant, reply, nowUtc, replyToMessageId: turn.MessageId));

        turn.SetTurnStatus(TurnStatus.Answered);
        conversation.FinishProcessing(nowUtc);
        await _conversations.SaveChangesAsync();
    }

    private static List<AITool> CreateTools(SchedulingTools schedulingTools, HandoffTool handoff, ToolExecutionGuard guard)
    {
        var tools = SchedulingToolNames
            .Select(name => (AITool)new GuardedAIFunction(
                AIFunctionFactory.Create(
                    typeof(SchedulingTools).GetMethod(name, BindingFlags.Public | BindingFlags.Instance)!,
                    schedulingTools),
                guard))
            .ToList();

        tools.Add(new GuardedAIFunction(
            AIFunctionFactory.Create(typeof(HandoffTool).GetMethod(nameof(HandoffTool.EncaminharParaClinica))!, handoff),
            guard));

        return tools;
    }

    private static string Join(string? first, string second) => first is null ? second : $"{first}\n{second}";

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;
}
