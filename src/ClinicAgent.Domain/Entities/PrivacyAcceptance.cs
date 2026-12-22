using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Aceite explícito de uma versão do aviso. É só inclusão: nunca é alterado nem sobrescrito. O texto da
// evidência fica aqui porque a conversa é apagada pela retenção.
public class PrivacyAcceptance
{
    public const int MaxEvidenceTextLength = 200;

    public Guid PrivacyAcceptanceId { get; private set; }
    public Guid ClinicId { get; private set; }

    // Em nome de quem.
    public Guid PatientId { get; private set; }

    public Guid PrivacyNoticeId { get; private set; }

    // Hash do conteúdo apresentado, além da versão: continua provando o que foi aceito.
    public string NoticeContentHash { get; private set; } = null!;

    // Quem manifestou, por qual contato, e a relação com o paciente.
    public Guid DeclarantPatientId { get; private set; }
    public Guid DeclarantContactId { get; private set; }
    public PatientRelationship Relationship { get; private set; }

    public ConversationChannel Channel { get; private set; }

    // Quando a mensagem de aceite chegou e quando o registro foi gravado (UTC).
    public DateTime AcceptedAt { get; private set; }
    public DateTime RecordedAt { get; private set; }

    // Evidência: a mensagem que mostrou o aviso e a resposta (frase de aceite, id no canal e HMAC do texto
    // original). Os ids não têm chave estrangeira porque a conversa pode ser apagada.
    public Guid ConversationId { get; private set; }
    public Guid NoticeMessageId { get; private set; }
    public Guid EvidenceMessageId { get; private set; }
    public string? EvidenceExternalMessageId { get; private set; }
    public string EvidenceText { get; private set; } = null!;
    public string? EvidenceFingerprint { get; private set; }

    public PrivacyNotice Notice { get; private set; } = null!;
    public Patient Patient { get; private set; } = null!;
    public Patient Declarant { get; private set; } = null!;

    private PrivacyAcceptance()
    {
    }

    public PrivacyAcceptance(
        PrivacyConsentRequest request,
        PrivacyNotice notice,
        PatientRelationship relationship,
        Guid declarantContactId,
        ConversationChannel channel,
        ConversationMessage evidence,
        string evidenceText,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(evidence);

        if (request.Status != PrivacyRequestStatus.Awaiting)
            throw new InvalidOperationException("Não há aviso de privacidade esperando resposta.");

        if (request.PrivacyNoticeId != notice.PrivacyNoticeId || !notice.IsCurrent)
            throw new InvalidOperationException("O aviso apresentado não é mais a versão vigente.");

        if (!notice.HasIntactContent)
            throw new InvalidOperationException("O conteúdo do aviso não confere com o que foi publicado.");

        if (evidence.Role != MessageRole.Patient || evidence.ConversationId != request.ConversationId)
            throw new InvalidOperationException("A evidência precisa ser uma mensagem do paciente nesta conversa.");

        if ((relationship == PatientRelationship.Self) != (request.PatientId == request.DeclarantPatientId))
            throw new InvalidOperationException("A relação com o paciente não confere com quem manifestou.");

        if (declarantContactId == Guid.Empty || !Enum.IsDefined(relationship) || !Enum.IsDefined(channel))
            throw new ArgumentException("O contato, a relação e o canal são obrigatórios.");

        if (string.IsNullOrWhiteSpace(evidenceText) || evidenceText.Length > MaxEvidenceTextLength)
            throw new ArgumentException("A frase de aceite é inválida.");

        PrivacyAcceptanceId = Guid.NewGuid();
        ClinicId = notice.ClinicId;
        PatientId = request.PatientId;
        PrivacyNoticeId = notice.PrivacyNoticeId;
        NoticeContentHash = notice.ContentHash;
        DeclarantPatientId = request.DeclarantPatientId;
        DeclarantContactId = declarantContactId;
        Relationship = relationship;
        Channel = channel;
        AcceptedAt = evidence.CreatedAt;
        RecordedAt = nowUtc;
        ConversationId = request.ConversationId;
        NoticeMessageId = request.NoticeMessageId;
        EvidenceMessageId = evidence.MessageId;
        EvidenceExternalMessageId = evidence.ExternalMessageId;
        EvidenceText = evidenceText;
        EvidenceFingerprint = evidence.ContentFingerprint;
    }

    // Vale só para exatamente este conteúdo.
    public bool Covers(PrivacyNotice notice) =>
        PrivacyNoticeId == notice.PrivacyNoticeId && NoticeContentHash == notice.ContentHash;
}
