using System.Reflection;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Application.Services.Scheduling;
using ClinicAgent.Application.UseCases.Privacy;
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
// - Aviso de privacidade: o texto oficial e a confirmação do aceite são escritos pelo código. Uma resposta explícita
//   do paciente é registrada mesmo que o modelo esqueça a ferramenta; uma ambígua nunca é. Se não dá para saber
//   quem está falando, o paciente é avisado, e a conversa vai para a clínica quando ele responde ou pede o aviso.
// - O que o modelo diz ter marcado, confirmado, remarcado ou cancelado é conferido com o banco (SchedulingClaims).
// - Modelo falhou: com operação concluída, responde pelo resultado gravado; sem operação, 503 e o turno
//   fica Failed (pode ser tentado de novo com o mesmo messageId).
public sealed partial class HandleChatMessageUseCase
{
    public const string CorrectionMessage =
        "[Aviso do sistema, não do paciente] Nenhuma consulta foi marcada, confirmada, remarcada ou cancelada nesta mensagem. " +
        "Se o paciente já pediu e concordou, chame a ferramenta agora, com as referências corretas. Se ainda falta algo, " +
        "pergunte, sem dizer que foi feito. Não comente este aviso.";

    public const string FallbackReply = "Desculpe, não consegui responder agora. Pode repetir, por favor?";
    public const string HandoffReply = "Vou passar sua conversa para a equipe da clínica, que vai responder por aqui.";
    public const string UrgentReply =
        "Isso precisa ser avaliado pela equipe da clínica, e já passei sua conversa para ela. " +
        "Se for uma emergência, ligue 192 ou procure um pronto-socorro agora.";
    public const string UnknownOutcomeReply =
        "Tive um problema técnico e não consegui confirmar se a sua solicitação foi concluída. " +
        "Não vou repetir nada automaticamente: passei sua conversa para a equipe da clínica, que vai verificar e responder por aqui.";
    public const string PatientNotIdentifiedReply =
        "Não consegui identificar com segurança para qual cadastro é a consulta que você pediu, então não reservei horário para ela. " +
        "Passei sua conversa para a equipe da clínica, que vai ajudar por aqui.";
    public const string PatientNotIdentifiedReason =
        "Marcar consulta: não deu para identificar o paciente com segurança entre cadastros com o mesmo nome";
    public const string UnknownOutcomeReason = "Operação com resultado desconhecido";

    private static readonly TimeSpan RecentRequest = TimeSpan.FromMinutes(30);

    // Depois disso, o nome citado pode ser de outro pedido.
    private static readonly TimeSpan IdentificationWindow = TimeSpan.FromHours(2);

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
    private readonly RegisterPrivacyManifestationUseCase _registerPrivacy;
    private readonly PrivacyReplyComposer _privacyReplies;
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
        RegisterPrivacyManifestationUseCase registerPrivacy,
        PrivacyReplyComposer privacyReplies,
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
        _registerPrivacy = registerPrivacy;
        _privacyReplies = privacyReplies;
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

        // Resposta ao aviso de privacidade, ou pedido para vê-lo, de alguém que não dá para identificar: nada é registrado.
        if (await _privacyReplies.NeedsIdentificationAsync(session, conversation, turn))
        {
            conversation.HandOffToHuman(PrivacyTexts.IdentityHandoffReason, nowUtc);
            await FinishTurnAsync(conversation, turn, PrivacyTexts.IdentityHandoffReply, ++lastSequence, nowUtc);
            return new ChatMessageResult(
                conversation.ConversationId, conversation.Status, PrivacyTexts.IdentityHandoffReply, true, false);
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

        var lines = history.Append(turn)
            .Select(m => new AssistantPrompt.ChatLine(m.Role == MessageRole.Patient, m.Content, m.CreatedAt))
            .ToList();
        // Para identificar o paciente contam também as mensagens que o modelo não conseguiu responder: uma delas pode ser a
        // correção ("errei, é o João Silva").
        var patientMessages = (await _conversations.ListLastMessagesAsync(conversation.ConversationId, _options.MaxHistoryMessages))
            .Where(m => m.Role == MessageRole.Patient && turn.CreatedAt - m.CreatedAt < IdentificationWindow)
            .Select(m => m.Content)
            .ToList();
        var schedulingTools = _toolsFactory.Create(session, patientMessages);
        var references = new ToolReferences();
        var data = new AssistantPrompt.Data(
            (await schedulingTools.ListarServicosAsync()).Data ?? [],
            (await schedulingTools.ListarProfissionaisAsync()).Data ?? [],
            (await schedulingTools.ListarPacientesAsync()).Data ?? [],
            (await schedulingTools.ListarMinhasConsultasAsync()).Data ?? [],
            lines,
            await schedulingTools.FindCitedPatientsAsync());

        var messages = new List<ChatMessage> { new(ChatRole.System, AssistantPrompt.Build(clinic, Now(), data, references)) };
        // Os avisos do sistema saem do histórico: o modelo os copiaria como se fossem dele, já desatualizados.
        messages.AddRange(history
            .Select(m => m.Role == MessageRole.Patient
                ? new ChatMessage(ChatRole.User, m.Content)
                : new ChatMessage(ChatRole.Assistant, SchedulingClaims.RemoveFacts(m.Content)))
            .Where(m => m.Text.Length > 0));
        messages.Add(new ChatMessage(ChatRole.User, turn.Content));

        var handoff = new HandoffTool(conversation, _timeProvider);
        var privacyTools = new PrivacyTools(session, turn.MessageId, _registerPrivacy);
        var guard = new ToolExecutionGuard(
            conversation, turn.MessageId, _executions, _conversations, _reconciler, _timeProvider,
            argument => references.DescribeOptionsAsync(argument, schedulingTools));
        var options = new ChatOptions { Tools = CreateTools(schedulingTools, handoff, privacyTools, guard, references, data.Appointments) };

        ChatResponse? response = null;
        Exception? modelError = null;

        // Pedido para marcar para um nome repetido: já se sabe que seria recusado (PatientIdentity), então nem chama o modelo, que
        // às vezes consulta horários até estourar o tempo. Se há consulta ativa, o pedido pode ser sobre ela: o modelo atende.
        var recent = lines.Where(m => m.FromPatient && turn.CreatedAt - m.SentAtUtc < RecentRequest).TakeLast(2).Select(m => m.Text).ToList();
        var citesSameName = data.Appointments.Count == 0 && await schedulingTools.CitesSameNameAsync(recent);
        var patientNotIdentified = citesSameName && recent.Any(text => BookingPattern().IsMatch(PrivacyAnswerDetector.Normalize(text)));

        if (!patientNotIdentified)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.ModelTimeoutSeconds));

            try
            {
                response = await _chatClient.GetResponseAsync(messages, options, timeout.Token);
                response = await CorrectAsync(response, messages, options, schedulingTools, guard, turn.MessageId, timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelado por quem chamou: o turno fica Processing e é verificado quando o prazo passar.
                throw;
            }
            catch (OperationCanceledException)
            {
                modelError = new AssistantModelException(AssistantModelFailure.Timeout,
                    $"O modelo não terminou em {_options.ModelTimeoutSeconds} s (Assistant:ModelTimeoutSeconds).");
            }
            catch (Exception exception)
            {
                modelError = exception;
            }
        }

        await RegisterExplicitPrivacyAnswerAsync(session, turn, privacyTools, guard, cancellationToken);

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

        // Paciente não identificado: só a recepção resolve, mesmo que o modelo não encaminhe ou diga outra coisa.
        // Se ele se perdeu até estourar o tempo, mandar de novo daria no mesmo.
        patientNotIdentified |= executions.Any(e => PatientIdentity.NeedsStaff(e.Error)) ||
                                citesSameName && modelError is AssistantModelException { Failure: AssistantModelFailure.Timeout };

        if (patientNotIdentified && !conversation.IsWithHuman)
            conversation.HandOffToHuman(PatientNotIdentifiedReason, Now());

        string reply;
        string? official = null;
        Func<Guid, Task>? onReplyCreated = null;

        if (guard.HasUnknownOutcome)
        {
            conversation.HandOffToHuman(UnknownOutcomeReason, Now());
            reply = Join(recovery, UnknownOutcomeReply);
        }
        else if (conversation.IsWithHuman)
        {
            // Encaminhado nesta resposta: o fluxo automático para aqui, com texto fixo.
            reply = Join(recovery, patientNotIdentified ? PatientNotIdentifiedReply : HandoffReply);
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
            var modelText = await VerifySchedulingClaimsAsync(LastText(response), schedulingTools, executions);
            var privacy = await _privacyReplies.ComposeAsync(
                session, clinic, conversation, turn, modelText, privacyTools.NoticeRequested,
                operationCompleted: executions.Any(e => e.Status == ToolExecutionStatus.Succeeded));
            official = privacy.Official;
            onReplyCreated = privacy.OnReplyCreated;

            // A confirmação vem do resultado gravado, não do que o modelo escreveu.
            reply = JoinParagraphs(RecoveryReply.DescribePrivacy(executions), privacy.ModelText)
                ?? (official is null ? FallbackReply : "");

            if (privacy.NeedsIdentification)
            {
                conversation.HandOffToHuman(PrivacyTexts.IdentityHandoffReason, Now());
                reply = Join(recovery, PrivacyTexts.IdentityHandoffReply);
            }
        }

        // O texto oficial entra inteiro e sem alteração; só o resto é limpo e, se preciso, cortado.
        var room = ConversationMessage.MaxContentLength - (official is null ? 0 : official.Length + 2);
        reply = PersonalDataRedactor.Redact(reply);

        if (reply.Length > room)
            reply = reply[..room];

        reply = JoinParagraphs(reply, official)!;

        await FinishTurnAsync(conversation, turn, reply, nextSequence, Now(), onReplyCreated);

        return new ChatMessageResult(
            conversation.ConversationId, conversation.Status, reply, conversation.IsWithHuman, false);
    }

    // Sobre texto normalizado. "Marquei", "desmarcar" e "consulta marcada" não são pedidos para marcar.
    [GeneratedRegex(@"\b(marcar|marca|marque|agendar|agenda|agende|reservar|reserva|reserve)\b")]
    private static partial Regex BookingPattern();

    // Modelos pequenos às vezes dizem "reservei" sem chamar a ferramenta, ou desistem quando ela recusa um argumento, e
    // repetem o mesmo erro na mensagem seguinte. O backend avisa o que aconteceu e dá uma segunda chance, uma só.
    // Nunca depois de uma operação concluída ou com resultado desconhecido: nada pode ser feito duas vezes.
    private async Task<ChatResponse> CorrectAsync(
        ChatResponse response, List<ChatMessage> messages, ChatOptions options, SchedulingTools tools,
        ToolExecutionGuard guard, Guid patientMessageId, CancellationToken cancellationToken)
    {
        if (guard.IsBlocked || guard.HasUnknownOutcome)
            return response;

        var executions = await _executions.ListByPatientMessageAsync(patientMessageId);

        if (executions.Any(e => e.Status == ToolExecutionStatus.Succeeded) ||
            !guard.LastArgumentsRejected && !CalledToolNotOffered(response, options) && !await HasFalseClaimAsync(LastText(response), tools))
            return response;

        try
        {
            return await _chatClient.GetResponseAsync(
                [.. messages, .. response.Messages, new ChatMessage(ChatRole.User, CorrectionMessage)], options, cancellationToken);
        }
        catch (Exception)
        {
            // A primeira resposta ainda serve: o que ela afirma de errado sai antes de chegar ao paciente.
            return response;
        }
    }

    private static async Task<bool> HasFalseClaimAsync(string text, SchedulingTools tools) =>
        SchedulingClaims.HasClaim(text) &&
        SchedulingClaims.HasFalseClaim(text, (await tools.ListarMinhasConsultasAsync()).Data ?? []);

    // Só a última mensagem é resposta. O que o modelo escreve entre uma ferramenta e outra ("vou verificar...") não é.
    private static string LastText(ChatResponse? response) =>
        response?.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant)?.Text.Trim() ?? "";

    // O modelo não confirma nada por conta própria: o que ele diz sobre a agenda precisa bater com o banco.
    private static async Task<string> VerifySchedulingClaimsAsync(
        string text, SchedulingTools tools, IReadOnlyList<ToolExecution> executions)
    {
        // Quem informa a situação da agenda é o sistema: uma cópia escrita pelo modelo pode estar errada.
        text = SchedulingClaims.RemoveFacts(text);

        // Só consulta o banco quando o texto afirma alguma coisa.
        IReadOnlyList<MyAppointmentInfo> active = [];

        if (SchedulingClaims.HasClaim(text))
        {
            var current = await tools.ListarMinhasConsultasAsync();
            active = current.Data ?? [];
        }

        return ToolReferences.RemoveFrom(SchedulingClaims.Verify(text, executions, active));
    }

    // O paciente respondeu ao aviso de forma explícita e o modelo não chamou a ferramenta (ou caiu antes): o
    // servidor registra pelo mesmo caminho, com o mesmo controle de repetição. Quem decide é a mensagem dele.
    private async Task RegisterExplicitPrivacyAnswerAsync(
        AssistantSession session, ConversationMessage turn, PrivacyTools tools, ToolExecutionGuard guard,
        CancellationToken cancellationToken)
    {
        if (guard.IsBlocked || guard.HasUnknownOutcome)
            return;

        // Se a ferramenta já registrou, não há mais pedido em espera e a resposta aqui é None.
        var answer = await _privacyReplies.ReadAnswerAsync(session, turn);

        if (!answer.IsExplicit)
            return;

        await guard.InvokeAsync(
            CreateFunction(tools, nameof(PrivacyTools.RegistrarManifestacaoPrivacidadeAsync)),
            new AIFunctionArguments { ["aceita"] = answer.Kind == PrivacyAnswerKind.Accept },
            cancellationToken);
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
        Conversation conversation, ConversationMessage turn, string reply, int sequence, DateTime nowUtc,
        Func<Guid, Task>? onReplyCreated = null)
    {
        var message = new ConversationMessage(
            conversation.ConversationId, sequence, MessageRole.Assistant, reply, nowUtc, replyToMessageId: turn.MessageId);
        await _conversations.AddMessageAsync(message);

        if (onReplyCreated is not null)
            await onReplyCreated(message.MessageId);

        turn.SetTurnStatus(TurnStatus.Answered);
        conversation.FinishProcessing(nowUtc);
        await _conversations.SaveChangesAsync();
    }

    private static List<AITool> CreateTools(
        SchedulingTools schedulingTools, HandoffTool handoff, PrivacyTools privacyTools, ToolExecutionGuard guard,
        ToolReferences references, IReadOnlyList<MyAppointmentInfo> active)
    {
        var tools = SchedulingToolNames
            .Where(name => CanBeUsed(name, active))
            .Select(name => CreateFunction(schedulingTools, name))
            .Append(CreateFunction(handoff, nameof(HandoffTool.EncaminharParaClinica)))
            .Append(CreateFunction(privacyTools, nameof(PrivacyTools.ApresentarAvisoPrivacidade)))
            .Append(CreateFunction(privacyTools, nameof(PrivacyTools.RegistrarManifestacaoPrivacidadeAsync)));

        return tools.Select(tool => (AITool)new GuardedAIFunction(tool, guard, references)).ToList();
    }

    // Só vai para o modelo a ferramenta que pode funcionar agora. Com todas à vista, ele tenta confirmar uma consulta que
    // ainda não reservou, inventa a referência dela e não sai disso. Não é autorização: as regras seguem nos casos de uso.
    private static bool CanBeUsed(string name, IReadOnlyList<MyAppointmentInfo> active) => name switch
    {
        nameof(SchedulingTools.ConfirmarConsultaAsync) => active.Any(a => a.Status == nameof(AppointmentStatus.Pending)),
        nameof(SchedulingTools.RemarcarConsultaAsync) or nameof(SchedulingTools.CancelarConsultaAsync) => active.Count > 0,
        _ => true
    };

    // O modelo pode chamar pelo nome uma ferramenta que não foi oferecida. Nada é executado.
    private static bool CalledToolNotOffered(ChatResponse response, ChatOptions options) =>
        response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>()
            .Any(call => options.Tools!.All(tool => tool.Name != call.Name));

    private static AIFunction CreateFunction(object target, string method) =>
        AIFunctionFactory.Create(target.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance)!, target);

    private static string? JoinParagraphs(string? first, string? second) =>
        string.Join("\n\n", new[] { first, second }.Where(text => !string.IsNullOrWhiteSpace(text))) is { Length: > 0 } text
            ? text
            : null;

    private static string Join(string? first, string second) => first is null ? second : $"{first}\n{second}";

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;
}
