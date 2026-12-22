using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Conversa de um contato com a clínica. Existe UMA por contato e clínica, permanente (como um chat do
// WhatsApp): não há várias conversas independentes. O modelo só recebe as últimas mensagens.
public class Conversation
{
    public const int MaxHandoffReasonLength = 500;
    public const int MaxReturnedByLength = 100;

    public Guid ConversationId { get; private set; }
    public Guid ClinicId { get; private set; }
    public Guid ContactId { get; private set; }
    public ConversationStatus Status { get; private set; }
    public string? HandoffReason { get; private set; }
    public DateTime? HandedOffAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime LastMessageAt { get; private set; }

    // Quem devolveu a conversa para a IA da última vez, e quando.
    public string? ReturnedBy { get; private set; }
    public DateTime? ReturnedAt { get; private set; }

    // Última vez que o paciente soube que a clínica precisa confirmar de quem é este telefone (aviso de
    // privacidade). Evita repetir a explicação a cada mensagem.
    public DateTime? IdentityUnclearNotifiedAt { get; private set; }

    // Turno em andamento: só uma mensagem é respondida por vez em cada conversa.
    public Guid? ProcessingMessageId { get; private set; }
    public DateTime? ProcessingStartedAt { get; private set; }

    // Muda a cada gravação; duas requisições que alteram a mesma conversa ao mesmo tempo não passam juntas.
    public Guid Version { get; private set; }

    public Clinic Clinic { get; private set; } = null!;
    public Contact Contact { get; private set; } = null!;

    public ICollection<ConversationMessage> Messages { get; private set; } = new List<ConversationMessage>();

    private Conversation()
    {
    }

    public Conversation(Guid clinicId, Guid contactId, DateTime nowUtc)
    {
        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        if (contactId == Guid.Empty)
            throw new ArgumentException("O contato é obrigatório.");

        ConversationId = Guid.NewGuid();
        ClinicId = clinicId;
        ContactId = contactId;
        Status = ConversationStatus.Assistant;
        CreatedAt = nowUtc;
        LastMessageAt = nowUtc;
        Version = Guid.NewGuid();
    }

    public bool IsWithHuman => Status == ConversationStatus.Human;

    // A IA (ou a regra) passa a conversa para a clínica.
    public void HandOffToHuman(string reason, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Informe o motivo da passagem para a clínica.");

        if (IsWithHuman)
            return;

        reason = reason.Trim();
        Status = ConversationStatus.Human;
        HandoffReason = reason.Length > MaxHandoffReasonLength ? reason[..MaxHandoffReasonLength] : reason;
        HandedOffAt = nowUtc;
        Version = Guid.NewGuid();
    }

    // A clínica devolve a conversa para a IA. O motivo e a data da passagem continuam gravados
    // até a próxima passagem, junto com quem devolveu.
    public void ReturnToAssistant(string returnedBy, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(returnedBy))
            throw new ArgumentException("Informe quem está devolvendo a conversa.");

        if (!IsWithHuman)
            throw new InvalidOperationException("A conversa já está com o assistente.");

        returnedBy = returnedBy.Trim();
        Status = ConversationStatus.Assistant;
        ReturnedBy = returnedBy.Length > MaxReturnedByLength ? returnedBy[..MaxReturnedByLength] : returnedBy;
        ReturnedAt = nowUtc;
        Version = Guid.NewGuid();
    }

    public void MarkIdentityUnclearNotified(DateTime nowUtc) => IdentityUnclearNotifiedAt = nowUtc;

    // Há um turno em andamento que ainda não passou do prazo?
    public bool IsProcessing(DateTime nowUtc, TimeSpan lease) =>
        ProcessingMessageId is not null && ProcessingStartedAt is not null && nowUtc - ProcessingStartedAt.Value < lease;

    public void StartProcessing(Guid patientMessageId, DateTime nowUtc)
    {
        ProcessingMessageId = patientMessageId;
        ProcessingStartedAt = nowUtc;
        LastMessageAt = nowUtc;
        Version = Guid.NewGuid();
    }

    public void FinishProcessing(DateTime nowUtc)
    {
        ProcessingMessageId = null;
        ProcessingStartedAt = null;
        Touch(nowUtc);
    }

    public void Touch(DateTime nowUtc)
    {
        LastMessageAt = nowUtc;
        Version = Guid.NewGuid();
    }
}
