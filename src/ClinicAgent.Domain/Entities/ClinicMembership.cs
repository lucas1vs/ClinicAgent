using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Associação de um usuário da equipe a uma clínica, com o papel dele nela.
// O usuário em si é do Identity (Infrastructure); aqui só guardamos o id.
public class ClinicMembership
{
    public Guid ClinicMembershipId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid ClinicId { get; private set; }

    public ClinicRole Role { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public bool IsActive { get; private set; }

    // Construtor utilizado pelo Entity Framework Core
    private ClinicMembership()
    {
    }

    public ClinicMembership(Guid userId, Guid clinicId, ClinicRole role, DateTime nowUtc)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("O usuário é obrigatório.");

        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        ClinicMembershipId = Guid.NewGuid();
        UserId = userId;
        ClinicId = clinicId;
        CreatedAt = nowUtc;
        IsActive = true;
        ChangeRole(role);
    }

    public void ChangeRole(ClinicRole role)
    {
        EnsureValidRole(role);
        Role = role;
    }

    public void Deactivate() => IsActive = false;

    public void Reactivate(ClinicRole role)
    {
        ChangeRole(role);
        IsActive = true;
    }

    public static void EnsureValidRole(ClinicRole role)
    {
        if (!Enum.IsDefined(role))
            throw new ArgumentException("Papel inválido. Use ClinicAdmin ou Receptionist.");
    }
}
