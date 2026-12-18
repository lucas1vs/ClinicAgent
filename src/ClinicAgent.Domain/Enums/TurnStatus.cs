namespace ClinicAgent.Domain.Enums;

// Estado de uma mensagem do paciente (o "turno").
public enum TurnStatus
{
    // O assistente está respondendo.
    Processing = 1,

    // Respondida (pelo modelo ou pela resposta de recuperação).
    Answered = 2,

    // O modelo falhou sem nenhuma operação feita. Pode ser tentada de novo com o mesmo id.
    Failed = 3,

    // Chegou com a conversa na clínica (ou foi encaminhada pela regra): fica para a equipe.
    ForClinic = 4
}
