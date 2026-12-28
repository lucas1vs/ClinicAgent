using OllamaSharp;

namespace ClinicAgent.Infrastructure.Services.Ai;

public enum AiHealthStatus
{
    Disabled,
    Unavailable,
    ModelNotInstalled,
    Ready
}

// Diz se o Ollama responde e se o modelo configurado está instalado. Não carrega o modelo nem gera texto.
public sealed class OllamaHealth(AiOptions options, OllamaApiClient? client = null)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public string? Model => options.Model;

    public async Task<AiHealthStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (client is null)
            return AiHealthStatus.Disabled;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            var installed = await client.ListLocalModelsAsync(timeout.Token);
            return installed.Any(m => SameModel(m.Name, options.Model!)) ? AiHealthStatus.Ready : AiHealthStatus.ModelNotInstalled;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return AiHealthStatus.Unavailable;
        }
    }

    // "modelo" e "modelo:latest" são o mesmo.
    private static bool SameModel(string installed, string configured) =>
        string.Equals(installed, configured.Contains(':') ? configured : $"{configured}:latest", StringComparison.OrdinalIgnoreCase);
}
