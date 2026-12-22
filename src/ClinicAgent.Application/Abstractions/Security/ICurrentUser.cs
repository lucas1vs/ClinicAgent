using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Abstractions.Security;

// Quem está autenticado. Tudo vem das claims do token, nunca do corpo ou da URL.
// Lança AuthenticationFailedException se não houver usuário autenticado.
public interface ICurrentUser
{
    Guid UserId { get; }

    // Nome para registrar quem fez a ação.
    string Name { get; }

    // Clínica ativa, escolhida e validada no login.
    Guid ClinicId { get; }

    ClinicRole Role { get; }

    Guid SessionId { get; }
}

// Alcance das consultas ao banco. O AppDbContext aplica isto em todas as entidades ligadas a uma clínica.
public interface IClinicScope
{
    // Verdadeiro só quando o acesso do sistema foi pedido explicitamente: rotinas automáticas,
    // inicialização e as rotas marcadas (retorno do Google e chat de demonstração).
    bool SeesAllClinics { get; }

    // Clínica visível nos outros casos. Guid.Empty (requisição sem login) não enxerga nada.
    // Lança InvalidOperationException se não houver requisição nem acesso do sistema.
    Guid ClinicId { get; }
}
