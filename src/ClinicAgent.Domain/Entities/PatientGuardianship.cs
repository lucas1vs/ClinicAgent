using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Responsável legal de um paciente menor de idade. É um vínculo explícito entre dois cadastros: usar o mesmo
// telefone não torna ninguém responsável.
public class PatientGuardianship
{
    public Guid PatientGuardianshipId { get; private set; }
    public Guid DependentPatientId { get; private set; }
    public Guid GuardianPatientId { get; private set; }
    public PatientRelationship Relationship { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public Patient Dependent { get; private set; } = null!;
    public Patient Guardian { get; private set; } = null!;

    private PatientGuardianship()
    {
    }

    public PatientGuardianship(Patient dependent, Patient guardian, PatientRelationship relationship, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(dependent);
        ArgumentNullException.ThrowIfNull(guardian);

        var today = DateOnly.FromDateTime(nowUtc);

        if (relationship is not (PatientRelationship.Parent or PatientRelationship.LegalGuardian))
            throw new ArgumentException("Informe se o responsável é mãe/pai (Parent) ou tutor/curador (LegalGuardian).");

        if (dependent.PatientId == guardian.PatientId)
            throw new InvalidOperationException("O paciente não pode ser responsável por si mesmo.");

        if (dependent.ClinicId is null || dependent.ClinicId != guardian.ClinicId)
            throw new InvalidOperationException("O responsável e o dependente precisam ser da mesma clínica.");

        if (!dependent.IsMinor(today))
            throw new InvalidOperationException("Só pacientes menores de idade têm responsável legal no cadastro.");

        if (!guardian.IsActive || !guardian.IsEmailVerified || guardian.IsMinor(today))
            throw new InvalidOperationException(
                "O responsável precisa ser maior de idade e ter o cadastro confirmado.");

        PatientGuardianshipId = Guid.NewGuid();
        DependentPatientId = dependent.PatientId;
        GuardianPatientId = guardian.PatientId;
        Relationship = relationship;
        CreatedAt = nowUtc;
    }
}
