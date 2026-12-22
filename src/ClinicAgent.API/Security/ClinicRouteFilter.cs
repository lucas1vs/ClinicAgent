using ClinicAgent.Application.Abstractions.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClinicAgent.API.Security;

// Vale para toda rota com {clinicId}: se não for a clínica ativa do token, responde 404, igual a uma
// clínica que não existe. Trocar o id na URL não troca de clínica; para isso é preciso novo login.
public sealed class ClinicRouteFilter : IResourceFilter
{
    private readonly IClinicScope _scope;

    public ClinicRouteFilter(IClinicScope scope)
    {
        _scope = scope;
    }

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.RouteData.Values.TryGetValue("clinicId", out var value) &&
            (!Guid.TryParse(value?.ToString(), out var clinicId) || clinicId != _scope.ClinicId))
        {
            context.Result = new NotFoundObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Clínica não encontrada."
            });
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
