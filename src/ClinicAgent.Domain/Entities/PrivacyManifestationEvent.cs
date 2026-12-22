using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// O que um aceite e uma recusa têm em comum: quem respondeu, por quem, a qual versão, por onde e com qual
// evidência. Cada um tem a própria tabela. É só inclusão: um evento gravado nunca é alterado nem sobrescrito. O
// texto da evidência fica aqui porque a conversa é apagada pela retenção.
public abstract class PrivacyManifestationEvent
{
    public const int MaxEvidenceTextLength = 200;

    public Guid ClinicId { get; private set; }

    // Em nome de quem.
    public Guid PatientId { get; private set; }

    public Guid PrivacyNoticeId { get; private set; }

    // Hash do conteúdo apresentado, além da versão: continua provando a que texto o paciente respondeu.
    public string NoticeContentHash { get; private set; } = null!;

    // Quem manifestou, por qual contato, e a relação com o paciente.
    public Guid DeclarantPatientId { get; private set; }
    public Guid DeclarantContactId { get; private set; }
    public PatientRelationship Relationship { get; private set; }

    public ConversationChannel Channel { get; private set; }

    // Quando a resposta do paciente chegou (UTC).
    public abstract DateTime OccurredAt { get; }

    // Quando o registro foi gravado (UTC).
    public DateTime RecordedAt { get; private set; }

    // Evidência: a mensagem que mostrou o aviso e a resposta (frase exata, id no canal e HMAC do texto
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

    protected PrivacyManifestationEvent()
    {
    }

    protected PrivacyManifestationEvent(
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
            throw new ArgumentException("A frase da manifestação é inválida.");

        ClinicId = notice.ClinicId;
        PatientId = request.PatientId;
        PrivacyNoticeId = notice.PrivacyNoticeId;
        NoticeContentHash = notice.ContentHash;
        DeclarantPatientId = request.DeclarantPatientId;
        DeclarantContactId = declarantContactId;
        Relationship = relationship;
        Channel = channel;
        RecordedAt = nowUtc;
        ConversationId = request.ConversationId;
        NoticeMessageId = request.NoticeMessageId;
        EvidenceMessageId = evidence.MessageId;
        EvidenceExternalMessageId = evidence.ExternalMessageId;
        EvidenceText = evidenceText;
        EvidenceFingerprint = evidence.ContentFingerprint;
    }
}
