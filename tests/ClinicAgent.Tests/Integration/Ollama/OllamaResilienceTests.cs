using System.Net;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Services.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using static ClinicAgent.Tests.Integration.Ollama.OllamaApiFactory;

namespace ClinicAgent.Tests.Integration.Ollama;

// O que acontece quando o Ollama de verdade falta, volta ou cai no meio de uma operação.
[Collection(OllamaTests.Category)]
[Trait("Category", OllamaTests.Category)]
public class OllamaResilienceTests(ITestOutputHelper output)
{
    [OllamaFact]
    public async Task Ollama_ShouldBeReachable_WithTheConfiguredModelInstalled()
    {
        using var factory = await StartAsync(output);

        Assert.Equal(AiHealthStatus.Ready, await factory.Services.GetRequiredService<OllamaHealth>().CheckAsync());
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health/ai")).StatusCode);

        var response = await factory.Services.GetRequiredService<IChatClient>()
            .GetResponseAsync("Responda apenas com a palavra OK.");
        Assert.False(string.IsNullOrWhiteSpace(response.Text));
    }

    [OllamaFact]
    public async Task ModelNotInstalled_ShouldAnswer503_AndKeepTheRestWorking()
    {
        using var factory = await StartAsync(output, model: "modelo-que-nao-existe:1b");

        var reply = await factory.TrySayAsync("Oi");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.StatusCode);
        Assert.Equal(AiHealthStatus.ModelNotInstalled, await factory.Services.GetRequiredService<OllamaHealth>().CheckAsync());
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health/database")).StatusCode);
    }

    [OllamaFact]
    public async Task WhenOllamaComesBack_TheSameMessageShouldBeAnswered()
    {
        await using var proxy = new OllamaProxy(OllamaTests.Endpoint);
        using var factory = await StartAsync(output, proxy.Endpoint); // a API sobe com o Ollama fora do ar

        var down = await factory.TrySayAsync("Quais serviços vocês fazem?", "m1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal(TurnStatus.Failed, await factory.ExecuteAsync(db => db.ConversationMessages.Select(m => m.TurnStatus).SingleAsync()));

        proxy.Start();
        Assert.Equal(HttpStatusCode.OK, (await factory.TrySayAsync("Quais serviços vocês fazem?", "m1")).StatusCode);

        // Cai e volta com a conversa em andamento: as conexões antigas morrem.
        proxy.Stop();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await factory.TrySayAsync("E quanto custa?", "m2")).StatusCode);
        proxy.Start();
        Assert.Equal(HttpStatusCode.OK, (await factory.TrySayAsync("E quanto custa?", "m2")).StatusCode);

        // Uma mensagem do paciente e uma resposta por turno, sem duplicar.
        Assert.Equal(4, await factory.ExecuteAsync(db => db.ConversationMessages.CountAsync()));
    }

    [OllamaFact]
    public async Task WhenOllamaDiesAfterCancelling_ShouldTellWhatWasDone_AndNotRepeat()
    {
        await using var proxy = new OllamaProxy(OllamaTests.Endpoint);
        proxy.Start();
        using var factory = await StartAsync(output, proxy.Endpoint);
        await factory.AddAppointmentAsync(Tuesday, 10);

        // O Ollama cai assim que o cancelamento é gravado, antes de o modelo escrever a resposta.
        factory.OnToolSucceeded = proxy.Stop;
        var reply = await factory.SayUntilAsync("Quero cancelar a minha consulta de amanhã às 10h. Já confirmo o cancelamento.",
            ["Sim, pode cancelar.", "Confirmo o cancelamento."],
            all => all.Any(a => a.Status == AppointmentStatus.Cancelled));

        Assert.Contains("Sua consulta foi cancelada.", reply.Text);
        var execution = Assert.Single(await factory.ExecutionsAsync());
        Assert.Equal(("CancelarConsulta", ToolExecutionStatus.Succeeded), (execution.ToolName, execution.Status));
    }
}
