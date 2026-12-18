using Microsoft.Extensions.AI;
using OllamaSharp;

namespace ClinicAgent.Tests.Unit.Infrastructure.Ai;

// Teste manual contra o Ollama de verdade. Fica pulado na suíte normal; para rodar:
//   set OLLAMA_TEST_MODEL=<modelo instalado>   (Windows cmd; no PowerShell: $env:OLLAMA_TEST_MODEL="...")
//   dotnet test --filter "FullyQualifiedName~OllamaConnectionTests"
// OLLAMA_TEST_ENDPOINT é opcional (padrão http://localhost:11434).
public class OllamaConnectionTests
{
    [OllamaFact]
    public async Task RealOllama_ShouldAnswerSimplePrompt()
    {
        var endpoint = Environment.GetEnvironmentVariable("OLLAMA_TEST_ENDPOINT") ?? "http://localhost:11434";
        var model = Environment.GetEnvironmentVariable("OLLAMA_TEST_MODEL")!;
        IChatClient client = new OllamaApiClient(new Uri(endpoint), model);

        var response = await client.GetResponseAsync("Responda apenas com a palavra OK.");

        Assert.False(string.IsNullOrWhiteSpace(response.Text));
    }
}

public sealed class OllamaFactAttribute : FactAttribute
{
    public OllamaFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OLLAMA_TEST_MODEL")))
            Skip = "Defina OLLAMA_TEST_MODEL para rodar contra o Ollama local.";
    }
}
