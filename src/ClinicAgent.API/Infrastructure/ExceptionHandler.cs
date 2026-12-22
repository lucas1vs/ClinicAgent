using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Application.Assistant;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ClinicAgent.API.Infrastructure;

// Converte as exceções das regras de negócio em respostas HTTP.
public sealed class ExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ExceptionHandler> _logger;

    public ExceptionHandler(ILogger<ExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, "Dados inválidos."),
            ArgumentException => (StatusCodes.Status400BadRequest, exception.Message),
            AuthenticationFailedException => (StatusCodes.Status401Unauthorized, exception.Message),
            KeyNotFoundException => (StatusCodes.Status404NotFound, exception.Message),
            InvalidOperationException => (StatusCodes.Status409Conflict, exception.Message),
            EmailDeliveryException => (StatusCodes.Status503ServiceUnavailable, exception.Message),
            AssistantUnavailableException => (StatusCodes.Status503ServiceUnavailable, exception.Message),
            CalendarUnavailableException => (StatusCodes.Status503ServiceUnavailable,
                "A agenda está indisponível no momento. Tente novamente em instantes."),
            _ => (StatusCodes.Status500InternalServerError, "Erro inesperado.")
        };

        if (status == StatusCodes.Status500InternalServerError)
            _logger.LogError(exception, "Erro não tratado.");
        else if (status == StatusCodes.Status503ServiceUnavailable)
            _logger.LogWarning(exception, "Serviço externo indisponível.");

        var problem = new ProblemDetails
        {
            Status = status,
            Title = title
        };

        if (exception is ValidationException validation)
        {
            problem.Extensions["errors"] = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());
        }

        httpContext.Response.StatusCode = status;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);

        return true;
    }
}
