using ClinicAgent.API.DTOs.Schedule;
using ClinicAgent.API.Security;
using ClinicAgent.Application.UseCases.Schedule;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

[ApiController]
[Route("api/schedule-blocks")]
[Authorize(Policy = ClinicPolicies.ClinicAdmin)]
public sealed class ScheduleBlocksController : ControllerBase
{
    // Bloqueia um período (ex.: o dia inteiro), cancela as consultas e avisa os pacientes.
    [HttpPost]
    [ProducesResponseType(typeof(ScheduleBlockResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<ScheduleBlockResponse>> Create(
        [FromBody] ScheduleBlockRequest request,
        [FromServices] BlockScheduleUseCase useCase)
    {
        var result = await useCase.ExecuteAsync(
            request.ProfessionalId, request.StartAt, request.EndAt, request.Reason);

        var block = result.Block;

        return Created(
            $"/api/schedule-blocks/{block.ScheduleBlockId}",
            new ScheduleBlockResponse(
                block.ScheduleBlockId, block.ProfessionalId, block.StartAt, block.EndAt,
                block.Reason, result.CancelledAppointmentIds));
    }

    [HttpDelete("{scheduleBlockId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(
        Guid scheduleBlockId,
        [FromServices] RemoveScheduleBlockUseCase useCase)
    {
        await useCase.ExecuteAsync(scheduleBlockId);

        return NoContent();
    }
}
