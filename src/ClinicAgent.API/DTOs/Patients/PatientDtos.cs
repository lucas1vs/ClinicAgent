using ClinicAgent.Domain.Entities;

namespace ClinicAgent.API.DTOs.Patients;

public sealed record RegisterPatientRequest(
    string PhoneNumber,
    string FirstName,
    string LastName,
    string Cpf,
    string Email,
    DateOnly? BirthDate,
    bool PrivacyNoticeAccepted);

public sealed record RegisterPatientResponse(
    Guid PatientId,
    Guid ContactId,
    Guid EmailVerificationId);

public sealed record VerifyEmailRequest(Guid EmailVerificationId, string Code);

public sealed record ResendEmailCodeRequest(Guid EmailVerificationId);

public sealed record RegisterDependentRequest(
    Guid GuardianContactId,
    string FirstName,
    string LastName,
    string Cpf,
    DateOnly BirthDate);

// Accepted confirma que o paciente (ou o responsável) aceitou o aviso desta clínica.
public sealed record AcceptPrivacyNoticeRequest(bool Accepted);

// O CPF nunca sai na resposta. PrivacyAcceptedAt vazio significa aceite pendente.
public sealed record PatientResponse(
    Guid PatientId,
    string FirstName,
    string LastName,
    string? Email,
    bool IsEmailVerified,
    DateOnly? BirthDate,
    DateTime? PrivacyAcceptedAt)
{
    public static PatientResponse From(Patient patient) => new(
        patient.PatientId,
        patient.FirstName,
        patient.LastName,
        patient.Email,
        patient.IsEmailVerified,
        patient.BirthDate,
        patient.PrivacyAcceptedAt);
}
