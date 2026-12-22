using ClinicAgent.Application.UseCases.Privacy;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Privacy;

public sealed record PublishPrivacyNoticeRequest(string Content);

// ContentIntact = false: o texto gravado não confere com o hash. O aviso não é apresentado nem aceito.
public sealed record PrivacyNoticeResponse(
    Guid PrivacyNoticeId,
    int Version,
    string Content,
    string ContentHash,
    bool ContentIntact,
    bool IsCurrent,
    DateTime PublishedAt,
    DateTime? SupersededAt)
{
    public static PrivacyNoticeResponse From(PrivacyNotice notice) => new(
        notice.PrivacyNoticeId, notice.Version, notice.Content, notice.ContentHash,
        notice.HasIntactContent, notice.IsCurrent, notice.PublishedAt, notice.SupersededAt);
}

public sealed record PendingPrivacyResponse(Guid PatientId, string FirstName, string LastName, bool HasUnprovenLegacyRecord)
{
    public static PendingPrivacyResponse From(Patient patient) => new(
        patient.PatientId, patient.FirstName, patient.LastName, patient.LegacyPrivacyAcceptedAt is not null);
}

// Type: "Acceptance" ou "Refusal". OccurredAt: quando a resposta do paciente chegou (UTC).
public sealed record PrivacyEventResponse(
    string Type,
    DateTime OccurredAt,
    DateTime RecordedAt,
    int NoticeVersion,
    string NoticeContentHash,
    Guid DeclarantPatientId,
    string DeclarantName,
    string Relationship,
    string Channel,
    string EvidenceText,
    Guid EvidenceMessageId,
    string? EvidenceExternalMessageId)
{
    public static PrivacyEventResponse From(PrivacyManifestationEvent manifestation) => new(
        manifestation is PrivacyAcceptance ? "Acceptance" : "Refusal",
        manifestation.OccurredAt,
        manifestation.RecordedAt,
        manifestation.Notice.Version,
        manifestation.NoticeContentHash,
        manifestation.DeclarantPatientId,
        $"{manifestation.Declarant.FirstName} {manifestation.Declarant.LastName}",
        manifestation.Relationship.ToString(),
        manifestation.Channel.ToString(),
        manifestation.EvidenceText,
        manifestation.EvidenceMessageId,
        manifestation.EvidenceExternalMessageId);
}

// Última vez que o aviso foi apresentado ao paciente. Status: "Awaiting", "Accepted" ou "Refused".
public sealed record PrivacyRequestResponse(int NoticeVersion, string Status, DateTime PresentedAt);

public sealed record GuardianResponse(Guid PatientId, string Name, string Relationship);

// Status: "NoNotice", "Pending", "Accepted" ou "NoticeCompromised", sempre sobre a versão vigente.
// LastRequest pode ser de uma versão anterior. History: aceites e recusas, do mais antigo para o mais novo.
// UnprovenLegacyRecordAt: data do modelo antigo, sem versão, canal nem evidência. Não vale como aceite.
public sealed record PatientPrivacyResponse(
    Guid PatientId,
    string Status,
    int? CurrentNoticeVersion,
    PrivacyRequestResponse? LastRequest,
    GuardianResponse? Guardian,
    DateTime? UnprovenLegacyRecordAt,
    IReadOnlyList<PrivacyEventResponse> History)
{
    public static PatientPrivacyResponse From(PatientPrivacy privacy) => new(
        privacy.Patient.PatientId,
        privacy.Status.ToString(),
        privacy.CurrentNotice?.Version,
        privacy.LastRequest is { } request
            ? new PrivacyRequestResponse(request.Notice.Version, request.Status.ToString(), request.PresentedAt)
            : null,
        privacy.Guardianship is { } guardianship
            ? new GuardianResponse(
                guardianship.GuardianPatientId,
                $"{guardianship.Guardian.FirstName} {guardianship.Guardian.LastName}",
                guardianship.Relationship.ToString())
            : null,
        privacy.Patient.LegacyPrivacyAcceptedAt,
        privacy.History.Select(PrivacyEventResponse.From).ToList());
}
