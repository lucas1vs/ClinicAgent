using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Conversa de um contato com a clínica. Existe uma por contato e clínica (como um chat do WhatsApp).
public class Conversation
{
    public const int MaxHandoffReasonLength = 500;

    public Guid ConversationId { get; private set; }
    public Guid ClinicId { get; private set; }
    public Guid ContactId { get; private set; }
    public ConversationStatus Status { get; private set; }
    public string? HandoffReason { get; private set; }
    public DateTime? HandedOffAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime LastMessageAt { get; private set; }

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
    }

    // A clínica devolve a conversa para a IA.
    public void ReturnToAssistant()
    {
        if (!IsWithHuman)
            throw new InvalidOperationException("A conversa já está com o assistente.");

        Status = ConversationStatus.Assistant;
        HandoffReason = null;
        HandedOffAt = null;
    }

    public void Touch(DateTime nowUtc) => LastMessageAt = nowUtc;
}
