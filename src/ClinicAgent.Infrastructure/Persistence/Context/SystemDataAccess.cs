using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Infrastructure.Persistence.Context;

// Autorização para o próprio sistema (rotinas automáticas, inicialização) enxergar todas as clínicas.
// Vale só para o escopo de injeção em que foi concedida e nasce negada: sem usuário logado e sem esta
// autorização, uma consulta filtrada lança erro em vez de devolver dados de todas as clínicas.
public sealed class SystemDataAccess
{
    public bool IsGranted { get; private set; }

    internal void Grant() => IsGranted = true;
}

public static class SystemDataAccessExtensions
{
    // O único jeito de obter o acesso do sistema. Dentro de uma requisição HTTP não tem efeito: lá vale
    // a clínica do token (ou o [SystemDataScope] da rota).
    public static IServiceScope CreateSystemScope(this IServiceScopeFactory factory)
    {
        var scope = factory.CreateScope();
        scope.ServiceProvider.GetRequiredService<SystemDataAccess>().Grant();
        return scope;
    }

    public static IServiceScope CreateSystemScope(this IServiceProvider services) =>
        services.GetRequiredService<IServiceScopeFactory>().CreateSystemScope();
}
