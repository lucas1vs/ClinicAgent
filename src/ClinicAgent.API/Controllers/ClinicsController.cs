using ClinicAgent.API.DTOs.Clinics;
using ClinicAgent.API.DTOs.Professionals;
using ClinicAgent.API.DTOs.Services;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.UseCases.Clinics;
using ClinicAgent.Application.UseCases.Professionals;
using ClinicAgent.Application.UseCases.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/clinics")]
[Authorize(Policy = ClinicPolicies.Staff)]
public sealed class ClinicsController : ControllerBase
{
    private readonly IClinicRepository _clinicRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IProfessionalRepository _professionalRepository;

    public ClinicsController(
        IClinicRepository clinicRepository,
        IServiceRepository serviceRepository,
        IProfessionalRepository professionalRepository)
    {
        _clinicRepository = clinicRepository;
        _serviceRepository = serviceRepository;
        _professionalRepository = professionalRepository;
    }

    // Cadastra outra clínica; quem cadastra vira administrador dela. A primeira clínica vem do Bootstrap.
    [HttpPost]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(ClinicResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<ClinicResponse>> Create(
        [FromBody] ClinicRequest request,
        [FromServices] RegisterClinicUseCase useCase)
    {
        var clinic = await useCase.ExecuteAsync(ToData(request));

        return CreatedAtAction(nameof(GetById), new { clinicId = clinic.ClinicId }, ClinicResponse.From(clinic));
    }

    [HttpGet("{clinicId:guid}")]
    [ProducesResponseType(typeof(ClinicResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicResponse>> GetById(Guid clinicId)
    {
        var clinic = await _clinicRepository.GetByIdAsync(clinicId);

        return clinic is null ? NotFound() : Ok(ClinicResponse.From(clinic));
    }

    [HttpPut("{clinicId:guid}")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(ClinicResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ClinicResponse>> Update(
        Guid clinicId,
        [FromBody] ClinicRequest request,
        [FromServices] UpdateClinicUseCase useCase)
    {
        var clinic = await useCase.ExecuteAsync(clinicId, ToData(request));

        return Ok(ClinicResponse.From(clinic));
    }

    [HttpGet("{clinicId:guid}/services")]
    [ProducesResponseType(typeof(IEnumerable<ServiceResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ServiceResponse>>> ListServices(
        Guid clinicId,
        [FromQuery] bool onlyActive = true)
    {
        var services = await _serviceRepository.ListByClinicAsync(clinicId, onlyActive);

        return Ok(services.Select(ServiceResponse.From));
    }

    [HttpPost("{clinicId:guid}/services")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(ServiceResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<ServiceResponse>> CreateService(
        Guid clinicId,
        [FromBody] ServiceRequest request,
        [FromServices] CreateServiceUseCase useCase)
    {
        var service = await useCase.ExecuteAsync(
            clinicId,
            new ServiceData(request.Name, request.DurationMinutes, request.Price, request.Description));

        return Created($"/api/services/{service.ServiceId}", ServiceResponse.From(service));
    }

    [HttpGet("{clinicId:guid}/professionals")]
    [ProducesResponseType(typeof(IEnumerable<ProfessionalResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ProfessionalResponse>>> ListProfessionals(Guid clinicId)
    {
        var professionals = await _professionalRepository.ListByClinicAsync(clinicId);

        return Ok(professionals.Select(ProfessionalResponse.From));
    }

    [HttpPost("{clinicId:guid}/professionals")]
    [Authorize(Policy = ClinicPolicies.ClinicAdmin)]
    [ProducesResponseType(typeof(ProfessionalResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProfessionalResponse>> CreateProfessional(
        Guid clinicId,
        [FromBody] ProfessionalRequest request,
        [FromServices] CreateProfessionalUseCase useCase)
    {
        var professional = await useCase.ExecuteAsync(
            clinicId,
            new ProfessionalData(
                request.FirstName, request.LastName, request.Specialty, request.Email, request.GoogleCalendarId));

        return Created(
            $"/api/professionals/{professional.ProfessionalId}",
            ProfessionalResponse.From(professional));
    }

    private static ClinicData ToData(ClinicRequest request) => new(
        request.Name, request.PhoneNumber, request.Address,
        request.TimeZoneId, request.PixKey, request.Information);
}
