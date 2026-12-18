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
}
