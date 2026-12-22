using System.Net;
using ClinicAgent.Infrastructure.Services.Ai;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;

namespace ClinicAgent.Tests.Integration.Api;

// Sobe a API de verdade em Development (lendo o appsettings.Development.json real).
// Nenhum teste aqui chama o Ollama.
public class AiStartupTests
{
    private sealed class DevelopmentFactory(Dictionary<string, string> settings) : ApiFactory
    {
        protected override string EnvironmentName => "Development";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
        }
    }

    [Fact]
    public void AsShipped_ShouldUseOllama_AndStartEvenWithItOffline()
    {
        // Endereço sem ninguém escutando: a API sobe do mesmo jeito.
        using var factory = new DevelopmentFactory(new() { ["Ai:Endpoint"] = "http://127.0.0.1:9" });

        factory.CreateClient();

        Assert.NotNull(factory.Services.GetService<IChatClient>()?.GetService<OllamaApiClient>());
        Assert.False(string.IsNullOrWhiteSpace(factory.Services.GetRequiredService<AiOptions>().Model));
    }

    [Fact]
    public async Task OllamaOffline_ShouldShowInHealth_WithoutAffectingTheRestOfTheApi()
    {
        using var factory = new DevelopmentFactory(new() { ["Ai:Endpoint"] = "http://127.0.0.1:9" });
        var client = factory.CreateClient();

        var ai = await client.GetAsync("/health/ai");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ai.StatusCode);
        Assert.Contains("Unavailable", await ai.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/database")).StatusCode);
    }

    [Fact]
    public async Task Disabled_ShouldStartWithoutChatClient()
    {
        using var factory = new DevelopmentFactory(new() { ["Ai:Enabled"] = "false" });
        var client = factory.CreateClient();

        Assert.Null(factory.Services.GetService<IChatClient>());
        Assert.Contains("Disabled", await (await client.GetAsync("/health/ai")).Content.ReadAsStringAsync());
    }

    [Fact]
    public void Development_EnabledWithModel_ShouldStartAndRegisterChatClient()
    {
        using var factory = new DevelopmentFactory(new()
        {
            ["Ai:Enabled"] = "true",
            ["Ai:Model"] = "modelo-de-teste"
        });

        factory.CreateClient();

        Assert.NotNull(factory.Services.GetService<IChatClient>());
    }

    [Fact]
    public void Development_EnabledWithoutModel_ShouldNotStart()
    {
        using var factory = new DevelopmentFactory(new() { ["Ai:Enabled"] = "true", ["Ai:Model"] = "" });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains("Ai:Model", Flatten(exception));
    }

    private static string Flatten(Exception exception) =>
        exception.InnerException is null
            ? exception.Message
            : exception.Message + " " + Flatten(exception.InnerException);
}
