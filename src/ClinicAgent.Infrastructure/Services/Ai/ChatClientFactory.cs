using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;

namespace ClinicAgent.Infrastructure.Services.Ai;

// Único lugar que conhece o provedor. O agente só vê IChatClient.
// Para outro provedor: um método como este, a própria tradução de falhas e a escolha por Ai:Provider em AddAi.
public static class ChatClientFactory
{
    public static OllamaApiClient CreateOllama(AiOptions options) =>
        new(new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(options.ConnectTimeoutSeconds),
            // Depois de um reinício do Ollama, o endereço do container pode mudar.
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            BaseAddress = options.EndpointUri,
            // Quem limita a resposta inteira é o agente (Assistant:ModelTimeoutSeconds). O padrão do HttpClient,
            // 100 s, cortaria antes dele uma resposta demorada em CPU.
            Timeout = Timeout.InfiniteTimeSpan
        }, options.Model!);

    // Parâmetros iguais em todas as chamadas. O que vier na chamada tem prioridade.
    public static void ApplyDefaults(ChatOptions chat, AiOptions options)
    {
        chat.Temperature ??= options.Temperature;
        chat.MaxOutputTokens ??= options.MaxOutputTokens;
        chat.AdditionalProperties ??= [];
        chat.AdditionalProperties.TryAdd(OllamaOption.NumCtx.Name, options.ContextTokens);
        chat.AdditionalProperties.TryAdd("keep_alive", options.KeepAlive);

        // Modelos sem raciocínio recusam Think = true, mas aceitam false.
        chat.AdditionalProperties.TryAdd(OllamaOption.Think.Name, options.Thinking);
    }
}
