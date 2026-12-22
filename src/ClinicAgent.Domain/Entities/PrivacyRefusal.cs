using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Recusa explícita de uma apresentação do aviso. O paciente pode recusar a mesma versão mais de uma vez, se o
// aviso for apresentado de novo: cada recusa é um registro. Não diz qual é o estado atual (PrivacyConsentRequest).
public class PrivacyRefusal : PrivacyManifestationEvent
{
    public Guid PrivacyRefusalId { get; private set; }
    public DateTime RefusedAt { get; private set; }

    public override DateTime OccurredAt => RefusedAt;

    private PrivacyRefusal()
    {
    }

    public PrivacyRefusal(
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
        PrivacyRefusalId = Guid.NewGuid();
        RefusedAt = evidence.CreatedAt;
    }
}
