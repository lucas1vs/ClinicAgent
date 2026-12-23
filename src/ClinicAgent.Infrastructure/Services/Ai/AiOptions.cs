namespace ClinicAgent.Infrastructure.Services.Ai;

// Configuração do modelo de IA (seção "Ai"). Os valores padrão ficam no appsettings.json.
// - Enabled: liga a IA. Desligada, nada é validado nem registrado, e a API sobe sem provedor.
// - Provider: só "Ollama" por enquanto. Outro provedor entra em ChatClientFactory e AddAi, sem mudar o agente.
// - Endpoint e Model: endereço do Ollama e modelo usado. Trocar de modelo é só trocar este valor.
// - MaxToolIterations: quantas rodadas de ferramentas o modelo pode fazer numa mesma mensagem.
// - Temperature: 0 deixa a escolha das ferramentas o mais repetível possível.
// - ContextTokens: memória de trabalho do modelo. Precisa caber o prompt, as ferramentas e o histórico: quando não
//   cabe, o Ollama descarta mensagens da conversa sem avisar.
// - MaxOutputTokens: tamanho máximo de cada resposta.
// - Thinking: raciocínio antes da resposta, nos modelos que têm isso. Mais lento.
// - KeepAlive: por quanto tempo o modelo fica carregado na memória sem uso ("30m", "-1" = sempre).
// - ConnectTimeoutSeconds: tempo para conectar. O tempo total da resposta é Assistant:ModelTimeoutSeconds.
// Com Enabled = true, qualquer valor inválido impede a API de subir. O Ollama fora do ar não impede.
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public const string OllamaProvider = "Ollama";

    public const int DefaultMaxToolIterations = 5;

    public const int MinContextTokens = 4096;

    public bool Enabled { get; set; }

    public string Provider { get; set; } = OllamaProvider;

    public string? Model { get; set; }

    public string? Endpoint { get; set; }

    public int MaxToolIterations { get; set; } = DefaultMaxToolIterations;

    public float Temperature { get; set; }

    public int ContextTokens { get; set; } = 8192;

    public int MaxOutputTokens { get; set; } = 1024;

    public bool Thinking { get; set; }

    public string KeepAlive { get; set; } = "30m";

    public int ConnectTimeoutSeconds { get; set; } = 5;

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

        else if (Model.EndsWith("cloud", StringComparison.OrdinalIgnoreCase))
            errors.Add($"Ai:Model '{Model}' roda nos servidores do Ollama, não no seu. As mensagens dos pacientes " +
                       "sairiam daqui: use um modelo local.");

        if (string.IsNullOrWhiteSpace(Endpoint))
            errors.Add("Ai:Endpoint não foi informado. Para o Ollama local use http://localhost:11434.");
        else if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) ||
                 (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            errors.Add($"Ai:Endpoint '{Endpoint}' não é uma URL http(s) absoluta. Exemplo: http://localhost:11434.");

        if (MaxToolIterations <= 0)
            errors.Add($"Ai:MaxToolIterations deve ser maior que zero (padrão {DefaultMaxToolIterations}).");

        if (Temperature is not (>= 0 and <= 2))
            errors.Add("Ai:Temperature deve ficar entre 0 e 2.");

        if (ContextTokens < MinContextTokens)
            errors.Add($"Ai:ContextTokens deve ser pelo menos {MinContextTokens}: menos que isso não cabem as regras e as ferramentas.");

        if (MaxOutputTokens <= 0 || MaxOutputTokens >= ContextTokens)
            errors.Add("Ai:MaxOutputTokens deve ser maior que zero e menor que Ai:ContextTokens.");

        if (string.IsNullOrWhiteSpace(KeepAlive))
            errors.Add("Ai:KeepAlive não foi informado. Exemplo: 30m.");

        if (ConnectTimeoutSeconds <= 0)
            errors.Add("Ai:ConnectTimeoutSeconds deve ser maior que zero.");

        if (errors.Count > 0)
            throw new InvalidOperationException(
                "Configuração de IA inválida: " + string.Join(" ", errors));
    }
}
