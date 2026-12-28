using ClinicAgent.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;

namespace ClinicAgent.Tests.Unit.Infrastructure.Ai;

// Nenhum teste aqui conversa com o Ollama: só a montagem do IChatClient e a validação da configuração.
public class AiRegistrationTests
{
    private static Dictionary<string, string?> ValidSettings() => new()
    {
        ["Ai:Enabled"] = "true",
        ["Ai:Provider"] = "Ollama",
        ["Ai:Endpoint"] = "http://localhost:11434",
        ["Ai:Model"] = "modelo-de-teste"
    };

    private static ServiceCollection Register(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration);
        return services;
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings) =>
        Register(settings).BuildServiceProvider();

    [Fact]
    public void WithValidConfiguration_ShouldResolveChatClientBackedByOllama()
    {
        using var provider = Build(ValidSettings());

        var client = provider.GetRequiredService<IChatClient>();

        Assert.NotNull(client.GetService<OllamaApiClient>());
    }

    [Fact]
    public void Pipeline_ShouldIncludeFunctionInvocationWithSafeDefaults()
    {
        using var provider = Build(ValidSettings());

        var functionInvocation = provider.GetRequiredService<IChatClient>().GetService<FunctionInvokingChatClient>();

        Assert.NotNull(functionInvocation);
        Assert.False(functionInvocation.IncludeDetailedErrors);
        Assert.False(functionInvocation.AllowConcurrentInvocation);
    }

    [Fact]
    public void Pipeline_WithoutMaxToolIterations_ShouldUseFive()
    {
        using var provider = Build(ValidSettings());

        var functionInvocation = provider.GetRequiredService<IChatClient>().GetService<FunctionInvokingChatClient>();

        Assert.Equal(5, functionInvocation!.MaximumIterationsPerRequest);
    }

    [Fact]
    public void Pipeline_ShouldApplyConfiguredMaxToolIterations()
    {
        var settings = ValidSettings();
        settings["Ai:MaxToolIterations"] = "3";
        using var provider = Build(settings);

        var functionInvocation = provider.GetRequiredService<IChatClient>().GetService<FunctionInvokingChatClient>();

        Assert.Equal(3, functionInvocation!.MaximumIterationsPerRequest);
    }

    [Fact]
    public void Disabled_ShouldNotRegisterChatClientNorValidate()
    {
        // Valores inválidos de propósito: desligada, a seção não é validada.
        using var provider = Build(new()
        {
            ["Ai:Enabled"] = "false",
            ["Ai:Provider"] = "OpenAI",
            ["Ai:Endpoint"] = "nao e uma url",
            ["Ai:Model"] = "",
            ["Ai:MaxToolIterations"] = "0"
        });

        Assert.Null(provider.GetService<IChatClient>());
    }

    [Fact]
    public void WithoutEnabled_ShouldBeDisabled()
    {
        var settings = ValidSettings();
        settings.Remove("Ai:Enabled");
        using var provider = Build(settings);

        Assert.Null(provider.GetService<IChatClient>());
    }

    [Fact]
    public void WithoutAiSection_ShouldNotRegisterChatClient()
    {
        using var provider = Build([]);

        Assert.Null(provider.GetService<IChatClient>());
    }

    [Theory]
    [InlineData("Ai:Provider", "OpenAI", "Ai:Provider")]
    [InlineData("Ai:Provider", "", "Ai:Provider")]
    [InlineData("Ai:Endpoint", "", "Ai:Endpoint")]
    [InlineData("Ai:Endpoint", "localhost:11434", "Ai:Endpoint")]
    [InlineData("Ai:Endpoint", "nao e uma url", "Ai:Endpoint")]
    [InlineData("Ai:Endpoint", "ftp://localhost:11434", "Ai:Endpoint")]
    [InlineData("Ai:Model", "", "Ai:Model")]
    [InlineData("Ai:Model", "   ", "Ai:Model")]
    [InlineData("Ai:MaxToolIterations", "0", "Ai:MaxToolIterations")]
    [InlineData("Ai:MaxToolIterations", "-1", "Ai:MaxToolIterations")]
    [InlineData("Ai:Model", "modelo:120b-cloud", "Ai:Model")]
    [InlineData("Ai:Temperature", "3", "Ai:Temperature")]
    [InlineData("Ai:ContextTokens", "2048", "Ai:ContextTokens")]
    [InlineData("Ai:MaxOutputTokens", "0", "Ai:MaxOutputTokens")]
    [InlineData("Ai:KeepAlive", " ", "Ai:KeepAlive")]
    [InlineData("Ai:ConnectTimeoutSeconds", "0", "Ai:ConnectTimeoutSeconds")]
    public void InvalidSetting_ShouldFailRegistrationWithClearMessage(string key, string value, string expectedInMessage)
    {
        var settings = ValidSettings();
        settings[key] = value;

        var exception = Assert.Throws<InvalidOperationException>(() => Register(settings));

        Assert.Contains(expectedInMessage, exception.Message);
    }

    [Fact]
    public void SeveralInvalidSettings_ShouldListAllProblemsInOneMessage()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Register(new()
        {
            ["Ai:Enabled"] = "true",
            ["Ai:Provider"] = "OpenAI",
            ["Ai:MaxToolIterations"] = "0"
        }));

        Assert.Contains("Ai:Provider", exception.Message);
        Assert.Contains("Ai:Model", exception.Message);
        Assert.Contains("Ai:Endpoint", exception.Message);
        Assert.Contains("Ai:MaxToolIterations", exception.Message);
    }
}
