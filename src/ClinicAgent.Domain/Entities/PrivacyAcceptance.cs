using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Aceite explícito de uma versão do aviso.
public class PrivacyAcceptance : PrivacyManifestationEvent
{
    public Guid PrivacyAcceptanceId { get; private set; }
    public DateTime AcceptedAt { get; private set; }

    public override DateTime OccurredAt => AcceptedAt;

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
        : base(request, notice, relationship, declarantContactId, channel, evidence, evidenceText, nowUtc)
    {
        PrivacyAcceptanceId = Guid.NewGuid();
        AcceptedAt = evidence.CreatedAt;
    }

    // Vale só para exatamente este conteúdo.
    public bool Covers(PrivacyNotice notice) =>
        PrivacyNoticeId == notice.PrivacyNoticeId && NoticeContentHash == notice.ContentHash;
}
