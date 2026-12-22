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

public sealed record PrivacyAcceptanceResponse(
    Guid PrivacyAcceptanceId,
    int NoticeVersion,
    string NoticeContentHash,
    DateTime AcceptedAt,
    DateTime RecordedAt,
    Guid DeclarantPatientId,
    string DeclarantName,
    string Relationship,
    string Channel,
    string EvidenceText,
    Guid EvidenceMessageId,
    string? EvidenceExternalMessageId)
{
    public static PrivacyAcceptanceResponse From(PrivacyAcceptance acceptance) => new(
        acceptance.PrivacyAcceptanceId,
        acceptance.Notice.Version,
        acceptance.NoticeContentHash,
        acceptance.AcceptedAt,
        acceptance.RecordedAt,
        acceptance.DeclarantPatientId,
        $"{acceptance.Declarant.FirstName} {acceptance.Declarant.LastName}",
        acceptance.Relationship.ToString(),
        acceptance.Channel.ToString(),
        acceptance.EvidenceText,
        acceptance.EvidenceMessageId,
        acceptance.EvidenceExternalMessageId);
}

public sealed record GuardianResponse(Guid PatientId, string Name, string Relationship);

// Status: "NoNotice", "Pending" ou "Accepted", sempre sobre a versão vigente. PresentedAt e RefusedAt também.
// UnprovenLegacyRecordAt: data do modelo antigo, sem versão, canal nem evidência. Não vale como aceite.
public sealed record PatientPrivacyResponse(
    Guid PatientId,
    string Status,
    int? CurrentNoticeVersion,
    DateTime? PresentedAt,
    DateTime? RefusedAt,
    GuardianResponse? Guardian,
    DateTime? UnprovenLegacyRecordAt,
    IReadOnlyList<PrivacyAcceptanceResponse> History)
{
    public static PatientPrivacyResponse From(PatientPrivacy privacy) => new(
        privacy.Patient.PatientId,
        privacy.Status.ToString(),
        privacy.CurrentNotice?.Version,
        privacy.CurrentRequest?.PresentedAt,
        privacy.CurrentRequest?.RefusedAt,
        privacy.Guardianship is { } guardianship
            ? new GuardianResponse(
                guardianship.GuardianPatientId,
                $"{guardianship.Guardian.FirstName} {guardianship.Guardian.LastName}",
                guardianship.Relationship.ToString())
            : null,
        privacy.Patient.LegacyPrivacyAcceptedAt,
        privacy.History.Select(PrivacyAcceptanceResponse.From).ToList());
}
