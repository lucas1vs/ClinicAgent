using Microsoft.AspNetCore.Identity;

namespace ClinicAgent.Infrastructure.Identity;

// Usuário da equipe. O papel não fica aqui: ele depende da clínica (ClinicMembership).
public class ApplicationUser : IdentityUser<Guid>
{
    public const int MaxEmailLength = 256;
    public const int MaxFullNameLength = 150;

    public string FullName { get; set; } = string.Empty;

    // Desliga a conta em todas as clínicas. Para tirar o acesso a uma clínica só, desative a associação.
    public bool IsActive { get; set; } = true;

    // Senha escolhida por outra pessoa; vira falso quando o próprio usuário troca.
    public bool HasTemporaryPassword { get; set; }

    public DateTime CreatedAt { get; set; }
}
