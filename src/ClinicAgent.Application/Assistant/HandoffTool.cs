using System.ComponentModel;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Assistant;

// Ferramenta que passa a conversa para a clínica (regras, seção 11). Só altera a conversa em memória;
// quem grava é o HandleChatMessageUseCase, junto com as mensagens. Depois dela, o ToolExecutionGuard
// recusa qualquer outra ferramenta e a resposta ao paciente é o texto fixo de encaminhamento.
public sealed class HandoffTool
{
    private readonly Conversation _conversation;
    private readonly TimeProvider _timeProvider;

    public HandoffTool(Conversation conversation, TimeProvider timeProvider)
    {
        _conversation = conversation;
        _timeProvider = timeProvider;
    }

    public bool HandedOff { get; private set; }
    public string? Reason { get; private set; }

    [Description("Passa a conversa para a equipe da clínica. Depois disso o assistente não responde mais " +
                 "nesta conversa até a clínica devolver.")]
    public string EncaminharParaClinica(
        [Description("Motivo curto, por exemplo: pediu atendente, reclamação, sintoma grave, exceção às regras.")]
        string motivo)
    {
        Reason = string.IsNullOrWhiteSpace(motivo) ? "Sem motivo informado" : motivo;
        _conversation.HandOffToHuman(Reason, _timeProvider.GetUtcNow().UtcDateTime);
        HandedOff = true;
        return "Conversa encaminhada para a clínica. Não chame mais nenhuma ferramenta.";
    }
}
