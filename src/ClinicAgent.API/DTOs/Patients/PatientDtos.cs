using System.Text.Json.Serialization;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.API.DTOs.Patients;

public sealed record RegisterPatientRequest(
    string PhoneNumber,
    string FirstName,
    string LastName,
    string Cpf,
    string Email,
    DateOnly? BirthDate);

public sealed record RegisterPatientResponse(
    Guid PatientId,
    Guid ContactId,
    Guid EmailVerificationId);

public sealed record VerifyEmailRequest(Guid EmailVerificationId, string Code);

public sealed record ResendEmailCodeRequest(Guid EmailVerificationId);

public sealed record RegisterDependentRequest(
    Guid GuardianPatientId,
    Guid GuardianContactId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PatientRelationship>))]
    PatientRelationship Relationship,
    string FirstName,
    string LastName,
    string Cpf,
    DateOnly BirthDate);

// Relationship: "Parent" (mãe ou pai) ou "LegalGuardian" (tutor ou curador).
public sealed record AssignGuardianRequest(
    Guid GuardianPatientId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PatientRelationship>))]
    PatientRelationship Relationship);

// O CPF nunca sai na resposta.
public sealed record PatientResponse(
    Guid PatientId,
    string FirstName,
    string LastName,
    string? Email,
    bool IsEmailVerified,
    DateOnly? BirthDate)
{
    public static PatientResponse From(Patient patient) => new(
        patient.PatientId,
        patient.FirstName,
        patient.LastName,
        patient.Email,
        patient.IsEmailVerified,
        patient.BirthDate);
}
