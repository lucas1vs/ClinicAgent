using System.Net;
using System.Text;
using System.Text.Json;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Infrastructure;
using ClinicAgent.Infrastructure.Services.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClinicAgent.Tests.Unit.Infrastructure.Ai;

// O cliente montado pela aplicação contra um servidor HTTP local que imita o protocolo do Ollama. Cobre as falhas
// que o Ollama de verdade não produz sob comando.
public sealed class OllamaCallClientTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly string _endpoint;
    private readonly ServiceProvider _provider;
    private readonly List<string> _logs = [];
    private string? _request;

    public OllamaCallClientTests()
    {
        var port = 20000 + Random.Shared.Next(20000);
        _endpoint = $"http://127.0.0.1:{port}/";
        _server.Prefixes.Add(_endpoint);

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(new ListLogger(_logs)));
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Enabled"] = "true",
            ["Ai:Endpoint"] = _endpoint,
            ["Ai:Model"] = "modelo-de-teste",
            ["Ai:ContextTokens"] = "6000",
            ["Ai:MaxOutputTokens"] = "300",
            ["Ai:KeepAlive"] = "10m"
        }).Build());
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _server.Close();
    }

    private async Task<ChatResponse> AskAsync(HttpStatusCode status, string body, CancellationToken cancellationToken = default)
    {
        _server.Start();
        var answer = Task.Run(async () =>
        {
            var context = await _server.GetContextAsync();
            _request = await new StreamReader(context.Request.InputStream).ReadToEndAsync();
            context.Response.StatusCode = (int)status;
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(body));
            context.Response.Close();
        });

        try
        {
            return await _provider.GetRequiredService<IChatClient>().GetResponseAsync("Oi", cancellationToken: cancellationToken);
        }
        finally
        {
            await answer;
        }
    }

    private static string Reply(string content, string doneReason = "stop") => JsonSerializer.Serialize(new
    {
        model = "modelo-de-teste", created_at = "2026-12-07T12:00:00Z", message = new { role = "assistant", content },
        done = true, done_reason = doneReason, prompt_eval_count = 10, eval_count = 5
    });

    [Fact]
    public async Task Request_ShouldCarryTheConfiguredParameters()
    {
        Assert.Equal("Olá!", (await AskAsync(HttpStatusCode.OK, Reply("Olá!"))).Text);

        using var request = JsonDocument.Parse(_request!);
        var options = request.RootElement.GetProperty("options");
        Assert.Equal("modelo-de-teste", request.RootElement.GetProperty("model").GetString());
        Assert.Equal("10m", request.RootElement.GetProperty("keep_alive").GetString());
        Assert.False(request.RootElement.GetProperty("think").GetBoolean());
        Assert.Equal(6000, options.GetProperty("num_ctx").GetInt32());
        Assert.Equal(300, options.GetProperty("num_predict").GetInt32());
        Assert.Equal(0, options.GetProperty("temperature").GetDouble());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, """{"error":"model 'modelo-de-teste' not found"}""", AssistantModelFailure.ModelNotInstalled)]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"modelo-de-teste does not support tools"}""", AssistantModelFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":"error parsing tool call: raw='CPF da Maria'"}""", AssistantModelFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "isto não é JSON da Maria", AssistantModelFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.OK, "", AssistantModelFailure.InvalidResponse)]
    public async Task ProviderFailure_ShouldBeClassified_WithoutLeakingContent(HttpStatusCode status, string body, AssistantModelFailure expected)
    {
        var exception = await Assert.ThrowsAsync<AssistantModelException>(() => AskAsync(status, body));

        Assert.Equal(expected, exception.Failure);
        Assert.DoesNotContain("Maria", exception.ToString());
        Assert.DoesNotContain(_logs, line => line.Contains("Maria"));
    }

    [Fact]
    public async Task ReplyCutByTheTokenLimit_ShouldNotBeUsed()
    {
        var exception = await Assert.ThrowsAsync<AssistantModelException>(() =>
            AskAsync(HttpStatusCode.OK, Reply("Sua consulta foi", doneReason: "length")));

        Assert.Equal(AssistantModelFailure.InvalidResponse, exception.Failure);
    }

    [Fact]
    public async Task ServerDown_ShouldBeUnavailable()
    {
        var exception = await Assert.ThrowsAsync<AssistantModelException>(() =>
            _provider.GetRequiredService<IChatClient>().GetResponseAsync("Oi"));

        Assert.Equal(AssistantModelFailure.Unavailable, exception.Failure);
        Assert.Equal(AiHealthStatus.Unavailable, await _provider.GetRequiredService<OllamaHealth>().CheckAsync());
    }

    [Fact]
    public async Task Log_ShouldHaveNumbersOnly_NeverTheConversation()
    {
        await AskAsync(HttpStatusCode.OK, Reply("Resposta secreta para a Maria"));

        Assert.Contains(_logs, line => line.Contains("10 tokens de entrada"));
        Assert.DoesNotContain(_logs, line => line.StartsWith("ClinicAgent") && line.Contains("Maria"));
    }

    private sealed class ListLogger(List<string> lines) : ILoggerProvider, ILogger
    {
        private string _category = "";

        public ILogger CreateLogger(string categoryName) => new ListLogger(lines) { _category = categoryName };
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (lines)
                lines.Add($"{_category}: {formatter(state, exception)} {exception}");
        }
    }
}
