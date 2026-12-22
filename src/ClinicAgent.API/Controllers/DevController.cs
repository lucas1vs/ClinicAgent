using ClinicAgent.Application.Abstractions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

// Ferramentas de diagnóstico, disponíveis só em desenvolvimento.
[ApiController]
[Route("api/dev")]
public sealed class DevController : ControllerBase
{
    public sealed record TestEmailRequest(string Email);

    public sealed record TestEmailResponse(string Provider, string Email, string Message);

    // Envia um e-mail de teste para conferir se o Gmail está configurado.
    [HttpPost("test-email")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(TestEmailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<TestEmailResponse>> TestEmail(
        [FromBody] TestEmailRequest request,
        [FromServices] IEmailService emailService,
        [FromServices] IWebHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
            return NotFound();

        if (string.IsNullOrWhiteSpace(request.Email))
            throw new ArgumentException("Informe o e-mail de destino.");

        await emailService.SendTestEmailAsync(request.Email.Trim(), cancellationToken);

        var message = emailService.ProviderName == "Gmail"
            ? "E-mail de teste enviado. Confira a caixa de entrada (e o spam)."
            : "E-mail não configurado: nada foi enviado. Defina a senha de app em user-secrets (veja o README).";

        return Ok(new TestEmailResponse(emailService.ProviderName, request.Email.Trim(), message));
    }
}
