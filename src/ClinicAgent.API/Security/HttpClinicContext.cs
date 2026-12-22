using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Identity;

namespace ClinicAgent.API.Security;

// Marca uma rota anônima que precisa enxergar dados sem usuário logado e que tem outra forma de saber
// com qual clínica está lidando (state assinado do Google, configuração do servidor).
[AttributeUsage(AttributeTargets.Method)]
public sealed class SystemDataScopeAttribute : Attribute;

// Contexto autenticado da requisição: o único lugar da API que lê a clínica ativa, e só das claims.
public sealed class HttpClinicContext : ICurrentUser, IClinicScope
{
    private readonly IHttpContextAccessor _accessor;

    public HttpClinicContext(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    public Guid UserId => RequireGuid(ClinicClaims.UserId);

    public string Name => Find(ClinicClaims.Name) ?? UserId.ToString();

    public Guid SessionId => RequireGuid(ClinicClaims.SessionId);

    public ClinicRole Role =>
        Enum.TryParse<ClinicRole>(Find(ClinicClaims.Role), out var role) ? role : throw NotAuthenticated();

    Guid ICurrentUser.ClinicId => RequireGuid(ClinicClaims.ClinicId);

    // Sem requisição HTTP é o próprio sistema (rotinas automáticas, inicialização). Numa requisição, tudo é
    // restrito, inclusive em rota anônima, a menos que a rota esteja marcada.
    public bool IsRestricted =>
        _accessor.HttpContext is { } http &&
        http.GetEndpoint()?.Metadata.GetMetadata<SystemDataScopeAttribute>() is null;

    // Sem login não há clínica visível (Guid.Empty não casa com nenhuma).
    Guid IClinicScope.ClinicId => Guid.TryParse(Find(ClinicClaims.ClinicId), out var id) ? id : Guid.Empty;

    private string? Find(string claim) =>
        _accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user.FindFirst(claim)?.Value : null;

    private Guid RequireGuid(string claim) =>
        Guid.TryParse(Find(claim), out var id) ? id : throw NotAuthenticated();

    private static AuthenticationFailedException NotAuthenticated() => new("É preciso entrar no sistema.");
}
