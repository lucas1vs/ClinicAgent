using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicAgent.Tests.Integration.Api;

public class AiStartupTests
{
    // Development com Ai:Model vazio (como vem no appsettings.Development.json): a API não pode subir.
    private sealed class DevelopmentWithoutModelFactory : ApiFactory
    {
        protected override string EnvironmentName => "Development";
    }

    [Fact]
    public void Development_WithoutModel_ShouldNotStart()
    {
        using var factory = new DevelopmentWithoutModelFactory();

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains("Ai:Model", Flatten(exception));
    }

    [Fact]
    public void Development_WithModel_ShouldStartAndResolveChatClient()
    {
        using var factory = new DevelopmentApiFactory();
        factory.CreateClient();

        Assert.NotNull(factory.Services.GetService<IChatClient>());
    }

    private static string Flatten(Exception exception) =>
        exception.InnerException is null
            ? exception.Message
            : exception.Message + " " + Flatten(exception.InnerException);
}
