using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IToolExecutionRepository
{
    Task<ToolExecution?> GetByKeyAsync(string idempotencyKey);

    Task<IReadOnlyList<ToolExecution>> ListByPatientMessageAsync(Guid patientMessageId);

    // Execuções ainda em Started na conversa (candidatas a verificação).
    Task<IReadOnlyList<ToolExecution>> ListStartedAsync(Guid conversationId);

    Task AddAsync(ToolExecution execution);

    // Lança ConversationConflictException se a chave de idempotência já existe.
    Task SaveChangesAsync();
}
