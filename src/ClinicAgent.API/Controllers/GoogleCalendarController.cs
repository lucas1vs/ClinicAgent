using System.Net;
using ClinicAgent.API.Infrastructure;
using ClinicAgent.API.Security;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.UseCases.Professionals;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Controllers;

// Retorno do login do Google. É aberto no navegador da clínica, por isso responde uma página simples.
[ApiController]
[Route("api/google-calendar")]
public sealed class GoogleCalendarController : ControllerBase
{
    // Anônima: quem chega aqui é o navegador voltando do Google, sem token. O profissional vem do state
    // assinado, que só é gerado para um administrador da clínica dele.
    [HttpGet("callback")]
    [AllowAnonymous]
    [SystemDataScope]
    [Produces("text/html")]
    public async Task<ContentResult> Callback(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        [FromServices] GoogleCalendarConnectState connectState,
        [FromServices] CompleteGoogleCalendarConnectionUseCase useCase,
        [FromServices] ILogger<GoogleCalendarController> logger,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Page(HttpStatusCode.BadRequest, "Agenda não conectada",
                error == "access_denied"
                    ? "Você cancelou a autorização no Google. Para conectar, clique em \"Conectar Google Agenda\" de novo."
                    : $"O Google devolveu um erro: {error}.");
        }

        var professionalId = connectState.Read(state);

        if (professionalId is null)
        {
            return Page(HttpStatusCode.BadRequest, "Link expirado",
                "Este link de conexão expirou ou é inválido. Gere um novo em \"Conectar Google Agenda\".");
        }

        if (string.IsNullOrWhiteSpace(code))
            return Page(HttpStatusCode.BadRequest, "Agenda não conectada", "O Google não enviou o código de autorização.");

        try
        {
            var status = await useCase.ExecuteAsync(
                professionalId.Value, code, connectState.RedirectUri(Request), cancellationToken);

            return Page(HttpStatusCode.OK, "Agenda conectada!",
                $"A agenda de {status.GoogleAccountEmail} está conectada ao ClinicAgent. Você já pode fechar esta página.");
        }
        catch (Exception exception) when (exception is ArgumentException or KeyNotFoundException)
        {
            return Page(HttpStatusCode.BadRequest, "Agenda não conectada", exception.Message);
        }
        catch (CalendarUnavailableException exception)
        {
            logger.LogWarning(exception, "Falha ao conectar o Google Agenda do profissional {ProfessionalId}", professionalId);

            return Page(HttpStatusCode.ServiceUnavailable, "Agenda não conectada",
                "O Google não respondeu agora. Tente de novo em alguns minutos.");
        }
    }

    private static ContentResult Page(HttpStatusCode status, string title, string message) => new()
    {
        StatusCode = (int)status,
        ContentType = "text/html; charset=utf-8",
        Content = $$"""
            <!DOCTYPE html>
            <html lang="pt-BR">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(title)}}</title></head>
            <body style="font-family: system-ui, sans-serif; max-width: 520px; margin: 4rem auto; padding: 0 1rem;">
            <h1>{{WebUtility.HtmlEncode(title)}}</h1>
            <p>{{WebUtility.HtmlEncode(message)}}</p>
            </body>
            </html>
            """
    };
}
