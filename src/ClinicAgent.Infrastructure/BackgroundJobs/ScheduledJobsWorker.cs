using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.UseCases.Auth;
using ClinicAgent.Application.UseCases.Jobs;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ClinicAgent.Infrastructure.BackgroundJobs;

// Roda as rotinas automáticas a cada intervalo (padrão: 1 minuto):
// expira reservas, envia lembretes, sinaliza quem não respondeu, acerta o Google Agenda e apaga
// históricos de conversa vencidos (Assistant:HistoryRetentionDays) e sessões de login antigas.
public sealed class ScheduledJobsWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScheduledJobsWorker> _logger;
    private readonly TimeSpan _interval;

    public ScheduledJobsWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<ScheduledJobsWorker> logger,
        TimeSpan interval)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _interval = interval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);

        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        // Cada rotina tem o próprio escopo, para a falha de uma não afetar as outras.
        await RunAsync("expirar reservas", cancellationToken, async sp =>
        {
            var count = await sp.GetRequiredService<ExpireHoldsUseCase>().ExecuteAsync();
            if (count > 0)
                _logger.LogInformation("{Count} reserva(s) expirada(s).", count);
        });

        await RunAsync("lembretes", cancellationToken, async sp =>
        {
            var result = await sp.GetRequiredService<AppointmentRemindersUseCase>().ExecuteAsync(cancellationToken);
            if (result.Sent > 0 || result.FlaggedUnanswered > 0)
                _logger.LogInformation(
                    "{Sent} lembrete(s) enviado(s), {Flagged} consulta(s) sinalizada(s) sem resposta.",
                    result.Sent, result.FlaggedUnanswered);
        });

        await RunAsync("sincronizar Google Agenda", cancellationToken, async sp =>
        {
            var count = await sp.GetRequiredService<SyncCalendarEventsUseCase>().ExecuteAsync(cancellationToken);
            if (count > 0)
                _logger.LogInformation("{Count} evento(s) acertado(s) no Google Agenda.", count);
        });

        await RunAsync("retenção do histórico de conversas", cancellationToken, async sp =>
        {
            var count = await sp.GetRequiredService<PurgeConversationHistoryUseCase>().ExecuteAsync();
            if (count > 0)
                _logger.LogInformation("{Count} conversa(s) apagada(s) pela retenção.", count);
        });

        await RunAsync("limpar sessões vencidas", cancellationToken, async sp =>
            await sp.GetRequiredService<PurgeExpiredSessionsUseCase>().ExecuteAsync());
    }

    private async Task RunAsync(string name, CancellationToken cancellationToken, Func<IServiceProvider, Task> job)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        try
        {
            using var scope = _scopeFactory.CreateSystemScope();
            await job(scope.ServiceProvider);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Falha na rotina automática: {Job}.", name);
        }
    }
}
