namespace ClinicAgent.Domain.Enums;

public enum ToolExecutionStatus
{
    // Gravado antes de chamar a operação. Se ficar assim depois do prazo, o resultado é desconhecido.
    Started = 1,

    // A operação foi concluída; o resultado fica gravado.
    Succeeded = 2,

    // A operação foi recusada pela regra de negócio (nada foi feito).
    Failed = 3,

    // Verificado depois: a operação não foi feita.
    NotExecuted = 4,

    // Não foi possível descobrir o estado real; a conversa vai para a clínica.
    Unknown = 5
}
