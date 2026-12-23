using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Application.Assistant;

// Protege as operações que alteram dados (marcar, confirmar, remarcar, cancelar, responder ao aviso de
// privacidade) contra repetição:
// 1. calcula a chave de idempotência (turno + ferramenta + argumentos normalizados);
// 2. se já existe registro com essa chave, devolve o resultado gravado e não executa de novo;
// 3. grava o registro com status Started ANTES de executar;
// 4. executa e grava Succeeded (com o resultado) ou Failed (recusa da regra de negócio);
// 5. erro inesperado: o resultado é desconhecido. Descarta as alterações pendentes, verifica o estado
//    real no banco e só então decide (Succeeded, NotExecuted ou, sem conclusão, Unknown).
// Também recusa, antes do registro: qualquer ferramenta quando a conversa está com a clínica, argumentos malformados e
// a confirmação de uma reserva feita nesta mesma mensagem.
//
// Concorrência: a chave vai em cada chamada (AIFunctionArguments.Context), sem estado compartilhado. Além
// disso, as ferramentas usam o mesmo DbContext (não é thread-safe), então o guard roda uma chamada por vez
// mesmo que o FunctionInvokingChatClient seja configurado com AllowConcurrentInvocation = true.
public sealed class ToolExecutionGuard
{
    // Chave em AIFunctionArguments.Context. Fica fora do esquema da ferramenta: o modelo não envia nem vê.
    public const string IdempotencyKeyContextKey = "clinicagent.idempotency-key";

    public static readonly IReadOnlySet<string> MutatingTools = new HashSet<string>(StringComparer.Ordinal)
    {
        "MarcarConsulta", "ConfirmarConsulta", "RemarcarConsulta", "CancelarConsulta",
        PrivacyTools.RegisterToolName
    };

    public const string BlockedByHumanMessage =
        "A conversa está com a equipe da clínica. Nenhuma ação automática é permitida.";

    public const string InProgressMessage =
        "Esta operação já está em andamento. Não tente de novo; aguarde.";

    public const string UnknownOutcomeMessage =
        "Não foi possível confirmar se a operação foi concluída. Não tente de novo; a equipe da clínica vai verificar.";

    public const string ConfirmTooSoonMessage =
        "Nada foi confirmado: a reserva acabou de ser feita, nesta mesma mensagem. Diga ao paciente o serviço, o dia e o " +
        "horário reservados e peça que ele confirme. Só chame ConfirmarConsulta depois da resposta dele.";

    private readonly Conversation _conversation;
    private readonly Guid _patientMessageId;
    private readonly IToolExecutionRepository _executions;
    private readonly IConversationRepository _conversations;
    private readonly ToolExecutionReconciler _reconciler;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, Task<string?>>? _listOptions;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ToolExecutionGuard(
        Conversation conversation,
        Guid patientMessageId,
        IToolExecutionRepository executions,
        IConversationRepository conversations,
        ToolExecutionReconciler reconciler,
        TimeProvider timeProvider,
        Func<string, Task<string?>>? listOptions = null)
    {
        _conversation = conversation;
        _patientMessageId = patientMessageId;
        _executions = executions;
        _conversations = conversations;
        _reconciler = reconciler;
        _timeProvider = timeProvider;
        _listOptions = listOptions;
    }

    // As alterações pendentes foram descartadas: quem chamou precisa recarregar a conversa.
    public bool ChangesDiscarded { get; private set; }

    // Alguma operação terminou sem que fosse possível descobrir o resultado.
    public bool HasUnknownOutcome { get; private set; }

    // A última chamada foi recusada por causa dos argumentos, e o modelo não tentou outra.
    public bool LastArgumentsRejected { get; private set; }

    public bool IsBlocked => _conversation.IsWithHuman;

    public async Task<object?> InvokeAsync(AIFunction inner, AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            return await InvokeOneAsync(inner, arguments, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<object?> InvokeOneAsync(AIFunction inner, AIFunctionArguments arguments, CancellationToken cancellationToken)
    {
        if (IsBlocked || HasUnknownOutcome)
            return ToolResult<string>.Fail(IsBlocked ? BlockedByHumanMessage : UnknownOutcomeMessage);

        var invalid = ToolArgumentValidator.Validate(inner, arguments);
        LastArgumentsRejected = invalid is not null;

        if (invalid is not null)
            return ToolResult<string>.Fail(await ExplainAsync(invalid));

        if (!MutatingTools.Contains(inner.Name))
            return await inner.InvokeAsync(arguments, cancellationToken);

        if (inner.Name == "ConfirmarConsulta" && await WasBookedInThisMessageAsync(ReadGuid(arguments, "appointmentId")))
            return ToolResult<string>.Fail(ConfirmTooSoonMessage);

        var key = ComputeKey(_patientMessageId, inner.Name, arguments);
        var existing = await _executions.GetByKeyAsync(key);

        if (existing is not null)
            return StoredResult(existing);

        var execution = new ToolExecution(
            _conversation.ConversationId, _patientMessageId, inner.Name, key,
            ReadGuid(arguments, "appointmentId"), Now());

        try
        {
            await _executions.AddAsync(execution);
            await _executions.SaveChangesAsync();
        }
        catch (ConversationConflictException)
        {
            // Outra requisição gravou a mesma chave agora há pouco.
            Discard();
            return ToolResult<string>.Fail(InProgressMessage);
        }

        object? result;

        try
        {
            result = await inner.InvokeAsync(WithIdempotencyKey(arguments, key), cancellationToken);
        }
        catch (Exception exception)
        {
            return await ResolveUnknownAsync(execution, exception.GetType().Name);
        }

        var json = ToJson(result);

        try
        {
            if (IsSuccess(json))
                execution.MarkSucceeded(json.GetRawText(), Now());
            else
                execution.MarkFailed(ReadError(json), Now());

            await _executions.SaveChangesAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A operação terminou, mas o registro não foi gravado (continua Started no banco):
            // verifica o estado real em vez de confiar no que está na memória.
            return await ResolveUnknownAsync(execution, exception.GetType().Name);
        }

        return json;
    }

    // Quem confirma é o paciente, depois de ver o que foi reservado. Sem isto, o modelo poderia reservar outro horário
    // e confirmar sozinho na mesma resposta.
    private async Task<bool> WasBookedInThisMessageAsync(Guid? appointmentId) =>
        (await _executions.ListByPatientMessageAsync(_patientMessageId)).Any(e =>
            e is { ToolName: "MarcarConsulta", Status: ToolExecutionStatus.Succeeded, ResultJson: not null } &&
            ReadAppointmentId(e.ResultJson) == appointmentId);

    private static Guid? ReadAppointmentId(string resultJson)
    {
        using var document = JsonDocument.Parse(resultJson);
        return TryGet(document.RootElement, "data", out var data) && TryGet(data, "appointmentId", out var id) &&
               id.TryGetGuid(out var value)
            ? value
            : null;
    }

    // Junta ao erro os valores que valem, para o modelo se corrigir na chamada seguinte.
    private async Task<string> ExplainAsync(ToolArgumentValidator.InvalidArgument invalid) =>
        _listOptions is not null && await _listOptions(invalid.Name) is { } options
            ? $"{invalid.Message} {options}"
            : invalid.Message;

    private async Task<object?> ResolveUnknownAsync(ToolExecution execution, string reason)
    {
        // Nada do que ficou pendente na memória pode ser gravado por engano depois.
        Discard();

        try
        {
            var stored = await _executions.GetByKeyAsync(execution.IdempotencyKey);

            if (stored is null)
            {
                HasUnknownOutcome = true;
                return ToolResult<string>.Fail(UnknownOutcomeMessage);
            }

            await _reconciler.ReconcileAsync(stored, _conversation.ClinicId, $"Erro inesperado: {reason}");
            await _executions.SaveChangesAsync();

            if (stored.Status == ToolExecutionStatus.Unknown)
            {
                HasUnknownOutcome = true;
                return ToolResult<string>.Fail(UnknownOutcomeMessage);
            }

            return StoredResult(stored);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Nem a verificação funcionou: o registro fica Started e é verificado no próximo turno.
            Discard();
            HasUnknownOutcome = true;
            return ToolResult<string>.Fail(UnknownOutcomeMessage);
        }
    }

    // Cópia dos argumentos desta chamada, com a chave no contexto (os argumentos originais não mudam).
    private static AIFunctionArguments WithIdempotencyKey(AIFunctionArguments arguments, string key)
    {
        var copy = new AIFunctionArguments(arguments) { Services = arguments.Services };
        copy.Context = arguments.Context is null
            ? new Dictionary<object, object?>()
            : new Dictionary<object, object?>(arguments.Context);
        copy.Context[IdempotencyKeyContextKey] = key;
        return copy;
    }

    public static string? ReadIdempotencyKey(AIFunctionArguments? arguments) =>
        arguments?.Context is { } context && context.TryGetValue(IdempotencyKeyContextKey, out var value)
            ? value as string
            : null;

    private void Discard()
    {
        _conversations.DiscardPendingChanges();
        ChangesDiscarded = true;
    }

    // Resultado gravado de uma execução anterior com a mesma chave.
    private static object StoredResult(ToolExecution execution) => execution.Status switch
    {
        ToolExecutionStatus.Succeeded => JsonDocument.Parse(execution.ResultJson!).RootElement.Clone(),
        ToolExecutionStatus.Started => ToolResult<string>.Fail(InProgressMessage),
        ToolExecutionStatus.Unknown => ToolResult<string>.Fail(UnknownOutcomeMessage),
        _ => ToolResult<string>.Fail(execution.Error ?? "A operação não foi feita.")
    };

    private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;

    public static string ComputeKey(Guid patientMessageId, string toolName, AIFunctionArguments arguments)
    {
        var builder = new StringBuilder();
        builder.Append(patientMessageId.ToString("N")).Append('|').Append(toolName);

        foreach (var (name, value) in arguments.OrderBy(a => a.Key, StringComparer.OrdinalIgnoreCase))
            builder.Append('|').Append(name.ToLowerInvariant()).Append('=').Append(Normalize(value));

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static string Normalize(object? value) => value switch
    {
        null => "",
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString()!.Trim().ToLowerInvariant(),
        JsonElement element => element.GetRawText(),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture).Trim().ToLowerInvariant(),
        _ => value.ToString()!.Trim().ToLowerInvariant()
    };

    private static Guid? ReadGuid(AIFunctionArguments arguments, string name)
    {
        var entry = arguments.FirstOrDefault(a => string.Equals(a.Key, name, StringComparison.OrdinalIgnoreCase));
        return Guid.TryParse(Normalize(entry.Value), out var id) ? id : null;
    }

    internal static JsonElement ToJson(object? result) =>
        result as JsonElement? ?? JsonSerializer.SerializeToElement(result, AIJsonUtilities.DefaultOptions);

    internal static bool IsSuccess(JsonElement json) =>
        TryGet(json, "success", out var success) && success.ValueKind == JsonValueKind.True;

    private static string ReadError(JsonElement json) =>
        TryGet(json, "error", out var error) && error.ValueKind == JsonValueKind.String
            ? error.GetString()!
            : "Operação recusada.";

    internal static bool TryGet(JsonElement json, string name, out JsonElement value)
    {
        value = default;

        if (json.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var property in json.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }
}

// Ferramenta como o modelo a vê: ids trocados por referências curtas, e toda execução passa pelo ToolExecutionGuard.
public sealed class GuardedAIFunction : DelegatingAIFunction
{
    private readonly ToolExecutionGuard _guard;
    private readonly ToolReferences _references;

    public GuardedAIFunction(AIFunction inner, ToolExecutionGuard guard, ToolReferences references) : base(inner)
    {
        _guard = guard;
        _references = references;
        JsonSchema = ToolReferences.DescribeAsText(inner.JsonSchema);
    }

    public override JsonElement JsonSchema { get; }

    protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) =>
        _references.Shorten(await _guard.InvokeAsync(InnerFunction, _references.Resolve(arguments), cancellationToken));
}
