using System.Diagnostics;
using System.Net;
using System.Text.Json;
using ClinicAgent.Application.Assistant;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp.Models.Exceptions;

namespace ClinicAgent.Infrastructure.Services.Ai;

// Fica logo acima do cliente do Ollama. Traduz as falhas dele para AssistantModelException e registra cada chamada.
// Não tenta de novo sozinho: quem decide é o turno (a mesma mensagem pode ser reenviada).
// O texto do erro do Ollama nunca vai para o log nem para a exceção: quando o modelo escreve uma chamada de
// ferramenta malformada, o Ollama devolve o que ele escreveu, que pode ter dados do paciente.
public sealed class OllamaCallClient : DelegatingChatClient
{
    private readonly string _model;
    private readonly ILogger<OllamaCallClient> _logger;

    public OllamaCallClient(IChatClient inner, string model, ILogger<OllamaCallClient> logger) : base(inner)
    {
        _model = model;
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        ChatResponse response;

        try
        {
            response = await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && Translate(exception) is { } failure)
        {
            throw failure;
        }

        // Cancelado no meio da leitura, o cliente do Ollama devolve uma resposta vazia em vez de falhar.
        cancellationToken.ThrowIfCancellationRequested();

        // Só números e nomes de ferramentas; nunca o conteúdo nem os argumentos.
        _logger.LogInformation(
            "Modelo {Model}: {ElapsedMs} ms, {InputTokens} tokens de entrada, {OutputTokens} de saída, ferramentas: {Tools}.",
            _model, watch.ElapsedMilliseconds, response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount,
            string.Join(", ", response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().Select(ToolName)));

        if (response.Messages.Count == 0)
            throw new AssistantModelException(AssistantModelFailure.InvalidResponse, "O Ollama devolveu uma resposta vazia.");

        if (response.FinishReason == ChatFinishReason.Length)
            throw new AssistantModelException(AssistantModelFailure.InvalidResponse,
                "A resposta do modelo foi cortada no limite de tokens (Ai:MaxOutputTokens ou Ai:ContextTokens).");

        return response;
    }

    private AssistantModelException? Translate(Exception exception) => exception switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => new(AssistantModelFailure.ModelNotInstalled,
            $"O modelo '{_model}' não está instalado no Ollama. Baixe com 'ollama pull {_model}'."),
        ModelDoesNotSupportToolsException => new(AssistantModelFailure.InvalidResponse,
            $"O modelo '{_model}' não aceita ferramentas. Escolha outro em Ai:Model."),
        // Sem resposta HTTP: conexão recusada, nome não encontrado ou queda no meio da geração.
        HttpRequestException { StatusCode: null } or IOException => new(AssistantModelFailure.Unavailable,
            $"Não foi possível falar com o Ollama ({exception.GetType().Name}). Confira se ele está no ar e o Ai:Endpoint."),
        // Falta de resposta ao conectar (ConnectTimeout).
        OperationCanceledException => new(AssistantModelFailure.Unavailable,
            "O Ollama não respondeu à conexão. Confira se ele está no ar e o Ai:Endpoint."),
        HttpRequestException { StatusCode: { } status } => new(AssistantModelFailure.InvalidResponse,
            $"O Ollama respondeu com erro {(int)status}. Veja o log dele."),
        // InvalidOperationException: corpo vazio.
        OllamaException or ResponseError or JsonException or InvalidOperationException => new(AssistantModelFailure.InvalidResponse,
            $"Resposta inválida do Ollama ({exception.GetType().Name})."),
        _ => null
    };

    // Um nome inventado pelo modelo é texto livre: só aparece no log se tiver cara de nome de ferramenta.
    private static string ToolName(FunctionCallContent call) =>
        call.Name.Length <= 60 && call.Name.All(char.IsAsciiLetterOrDigit) ? call.Name : "(desconhecida)";
}
