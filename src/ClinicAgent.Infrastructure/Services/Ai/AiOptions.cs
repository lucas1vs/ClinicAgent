namespace ClinicAgent.Infrastructure.Services.Ai;

// Configuração do modelo de IA (seção "Ai").
// - Enabled: liga a IA. Desligada (padrão), nada é validado nem registrado e a API sobe sem Ollama.
// - Provider: só "Ollama" por enquanto (IA local e gratuita).
// - Model: nome de um modelo instalado no Ollama (veja com "ollama list").
// - Endpoint: endereço do Ollama, normalmente http://localhost:11434.
// - MaxToolIterations: quantas rodadas de ferramentas o modelo pode fazer numa mesma mensagem.
// Com Enabled = true, qualquer valor inválido impede a API de subir.
// Nada aqui conversa com o Ollama: ele só é chamado quando a IA for usada.
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public const string OllamaProvider = "Ollama";

    public const int DefaultMaxToolIterations = 5;

    public bool Enabled { get; set; }

    public string Provider { get; set; } = OllamaProvider;

    public string? Model { get; set; }

    public string? Endpoint { get; set; }

    public int MaxToolIterations { get; set; } = DefaultMaxToolIterations;

    // Só use depois de Validate(): aqui o endereço já foi conferido.
    public Uri EndpointUri => new(Endpoint!, UriKind.Absolute);

    // Junta todos os problemas numa mensagem só, para corrigir tudo de uma vez.
    public void Validate()
    {
        var errors = new List<string>();

        if (!string.Equals(Provider, OllamaProvider, StringComparison.OrdinalIgnoreCase))
            errors.Add($"Ai:Provider '{Provider}' não é suportado. Use '{OllamaProvider}'.");

        if (string.IsNullOrWhiteSpace(Model))
            errors.Add("Ai:Model não foi informado. Baixe um modelo com 'ollama pull <modelo>', " +
                       "confira os instalados com 'ollama list' e coloque o nome em Ai:Model.");

        if (string.IsNullOrWhiteSpace(Endpoint))
            errors.Add("Ai:Endpoint não foi informado. Para o Ollama local use http://localhost:11434.");
        else if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) ||
                 (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            errors.Add($"Ai:Endpoint '{Endpoint}' não é uma URL http(s) absoluta. Exemplo: http://localhost:11434.");

        if (MaxToolIterations <= 0)
            errors.Add($"Ai:MaxToolIterations deve ser maior que zero (padrão {DefaultMaxToolIterations}).");

        if (errors.Count > 0)
            throw new InvalidOperationException(
                "Configuração de IA inválida: " + string.Join(" ", errors));
    }
}
