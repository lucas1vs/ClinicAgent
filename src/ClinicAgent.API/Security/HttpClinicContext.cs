using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Identity;
using ClinicAgent.Infrastructure.Persistence.Context;

namespace ClinicAgent.API.Security;

// Marca uma rota anônima que precisa enxergar dados sem usuário logado e que tem outra forma de saber
// com qual clínica está lidando (state assinado do Google, configuração do servidor).
[AttributeUsage(AttributeTargets.Method)]
public sealed class SystemDataScopeAttribute : Attribute;

// Contexto autenticado da requisição: o único lugar da API que lê a clínica ativa, e só das claims.
public sealed class HttpClinicContext : ICurrentUser, IClinicScope
{
    private readonly IHttpContextAccessor _accessor;
    private readonly SystemDataAccess _systemAccess;

    public HttpClinicContext(IHttpContextAccessor accessor, SystemDataAccess systemAccess)
    {
        _accessor = accessor;
        _systemAccess = systemAccess;
    }

    public Guid UserId => RequireGuid(ClinicClaims.UserId);

    public string Name => Find(ClinicClaims.Name) ?? UserId.ToString();

    public Guid SessionId => RequireGuid(ClinicClaims.SessionId);

    public ClinicRole Role =>
        Enum.TryParse<ClinicRole>(Find(ClinicClaims.Role), out var role) ? role : throw NotAuthenticated();

    Guid ICurrentUser.ClinicId => RequireGuid(ClinicClaims.ClinicId);

    // Numa requisição só a marca da rota dá acesso a todas as clínicas; o acesso do sistema é ignorado.
    // Fora de uma requisição, só um escopo criado com CreateSystemScope.
    public bool SeesAllClinics => _accessor.HttpContext is { } http
        ? http.GetEndpoint()?.Metadata.GetMetadata<SystemDataScopeAttribute>() is not null
        : _systemAccess.IsGranted;

    // Requisição sem login não tem clínica visível (Guid.Empty não casa com nenhuma). Sem requisição e sem
    // acesso do sistema é erro de programação: falha em vez de adivinhar o alcance.
    Guid IClinicScope.ClinicId
    {
        get
        {
            if (_accessor.HttpContext is null && !_systemAccess.IsGranted)
                throw new InvalidOperationException(
                    "Consulta sem clínica ativa. Código do sistema deve usar um escopo criado com CreateSystemScope().");

            return Guid.TryParse(Find(ClinicClaims.ClinicId), out var id) ? id : Guid.Empty;
        }
    }

    private string? Find(string claim) =>
        _accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user.FindFirst(claim)?.Value : null;

    private Guid RequireGuid(string claim) =>
        Guid.TryParse(Find(claim), out var id) ? id : throw NotAuthenticated();

    private static AuthenticationFailedException NotAuthenticated() => new("É preciso entrar no sistema.");
}
