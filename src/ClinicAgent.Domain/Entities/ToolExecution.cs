using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Registro de uma operação que altera dados (marcar, confirmar, remarcar, cancelar) pedida pelo assistente.
// É gravado ANTES da operação, com status Started, e atualizado depois. A chave de idempotência é única:
// a mesma operação do mesmo turno nunca roda duas vezes.
public class ToolExecution
{
    public const int KeyLength = 64;
    public const int MaxToolNameLength = 50;
    public const int MaxResultLength = 2000;
    public const int MaxErrorLength = 500;

    public Guid ToolExecutionId { get; private set; }
    public Guid ConversationId { get; private set; }

    // Mensagem do paciente (turno) em que a operação foi pedida.
    public Guid PatientMessageId { get; private set; }

    public string ToolName { get; private set; } = null!;
    public string IdempotencyKey { get; private set; } = null!;

    // Consulta alvo (confirmar, remarcar, cancelar), usada na verificação do estado real.
    public Guid? TargetAppointmentId { get; private set; }

    public ToolExecutionStatus Status { get; private set; }

    // Resultado mínimo (sem dados do paciente), em JSON. Só existe com Succeeded.
    public string? ResultJson { get; private set; }

    public string? Error { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    private ToolExecution()
    {
    }

    public ToolExecution(
        Guid conversationId,
        Guid patientMessageId,
        string toolName,
        string idempotencyKey,
        Guid? targetAppointmentId,
        DateTime nowUtc)
    {
        if (conversationId == Guid.Empty || patientMessageId == Guid.Empty)
            throw new ArgumentException("A conversa e a mensagem são obrigatórias.");

        if (string.IsNullOrWhiteSpace(toolName) || toolName.Length > MaxToolNameLength)
            throw new ArgumentException("Nome de ferramenta inválido.");

        if (idempotencyKey is not { Length: KeyLength })
            throw new ArgumentException($"A chave de idempotência deve ter {KeyLength} caracteres.");

        ToolExecutionId = Guid.NewGuid();
        ConversationId = conversationId;
        PatientMessageId = patientMessageId;
        ToolName = toolName;
        IdempotencyKey = idempotencyKey;
        TargetAppointmentId = targetAppointmentId;
        Status = ToolExecutionStatus.Started;
        StartedAt = nowUtc;
    }

    public bool IsFinished => Status != ToolExecutionStatus.Started;

    public void MarkSucceeded(string resultJson, DateTime nowUtc)
    {
        EnsureStarted();

        if (string.IsNullOrWhiteSpace(resultJson) || resultJson.Length > MaxResultLength)
            throw new ArgumentException("Resultado inválido.");

        Status = ToolExecutionStatus.Succeeded;
        ResultJson = resultJson;
        CompletedAt = nowUtc;
    }

    public void MarkFailed(string error, DateTime nowUtc) => Finish(ToolExecutionStatus.Failed, error, nowUtc);

    public void MarkNotExecuted(string reason, DateTime nowUtc) => Finish(ToolExecutionStatus.NotExecuted, reason, nowUtc);

    public void MarkUnknown(string reason, DateTime nowUtc) => Finish(ToolExecutionStatus.Unknown, reason, nowUtc);

    private void Finish(ToolExecutionStatus status, string error, DateTime nowUtc)
    {
        EnsureStarted();
        error = string.IsNullOrWhiteSpace(error) ? "Sem detalhe." : error.Trim();
        Status = status;
        Error = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
        CompletedAt = nowUtc;
    }

    private void EnsureStarted()
    {
        if (Status != ToolExecutionStatus.Started)
            throw new InvalidOperationException("A execução já foi finalizada.");
    }
}
