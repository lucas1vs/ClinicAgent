namespace ClinicAgent.Application.Assistant;

// Configuração do assistente (seção "Assistant").
public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    // Clínica atendida (a versão 1 atende uma clínica só).
    public Guid ClinicId { get; set; }

    // Telefone do contato usado pela rota de demonstração (só em Development).
    public string? DemoContactPhone { get; set; }

    // Quantas mensagens anteriores vão para o modelo a cada interação.
    public int MaxHistoryMessages { get; set; } = 20;

    // Tamanho máximo da mensagem do paciente.
    public int MaxPatientMessageLength { get; set; } = 1000;

    // Tempo máximo de uma resposta do modelo (com as chamadas de ferramentas).
    public int ModelTimeoutSeconds { get; set; } = 240;

    // Prazo do turno em andamento. Tem que ser maior que ModelTimeoutSeconds: passado o prazo, a
    // requisição original com certeza terminou, e o que ficou em Started pode ser verificado.
    public int TurnLeaseSeconds { get; set; } = 300;

    // Conversas sem mensagens há mais que isso (com o assistente ou com a clínica) são apagadas pela rotina
    // automática. 0 desliga.
    public int HistoryRetentionDays { get; set; } = 180;

    public TimeSpan TurnLease => TimeSpan.FromSeconds(Math.Max(TurnLeaseSeconds, ModelTimeoutSeconds + 30));
}
