using ClinicAgent.API.DTOs.Services;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/services")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class ServicesController : ControllerBase
{
    [HttpGet("{serviceId:guid}")]
    [ProducesResponseType(typeof(ServiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ServiceResponse>> GetById(
        Guid serviceId,
        [FromServices] IServiceRepository repository)
    {
        var service = await repository.GetByIdAsync(serviceId);

        return service is null ? NotFound() : Ok(ServiceResponse.From(service));
    }

    [HttpPut("{serviceId:guid}")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(ServiceResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ServiceResponse>> Update(
        Guid serviceId,
        [FromBody] ServiceRequest request,
        [FromServices] UpdateServiceUseCase useCase)
    {
        var service = await useCase.ExecuteAsync(
            serviceId,
            new ServiceData(request.Name, request.DurationMinutes, request.Price, request.Description),
            request.IsActive);

        return Ok(ServiceResponse.From(service));
    }
}
