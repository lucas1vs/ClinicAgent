using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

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
    public void Development_AsShipped_ShouldStartWithAiDisabled()
    {
        using var factory = new DevelopmentFactory([]);

        factory.CreateClient();

        Assert.Null(factory.Services.GetService<IChatClient>());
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
        using var factory = new DevelopmentFactory(new() { ["Ai:Enabled"] = "true" });

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains("Ai:Model", Flatten(exception));
    }

    private static string Flatten(Exception exception) =>
        exception.InnerException is null
            ? exception.Message
            : exception.Message + " " + Flatten(exception.InnerException);
}
