using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Abstractions.Persistence;

public sealed record ClinicUser(
    Guid UserId,
    string Email,
    string FullName,
    ClinicRole Role,
    bool IsActive,
    DateTime CreatedAt);

// Associações entre usuários e clínicas. Não passam pelo filtro automático de clínica (o login acontece
// antes de haver clínica ativa), por isso todo método recebe a clínica explicitamente.
public interface IClinicMembershipRepository
{
    Task<ClinicMembership?> GetAsync(Guid userId, Guid clinicId);

    // Só devolve se usuário, associação e clínica estiverem ativos.
    Task<ClinicMembership?> GetUsableAsync(Guid userId, Guid clinicId);

    // Usuários vinculados à clínica (ativos e inativos). Não informa se eles atendem em outras clínicas.
    Task<IReadOnlyList<ClinicUser>> ListByClinicAsync(Guid clinicId);

    Task<bool> HasActiveAdminAsync(Guid clinicId, Guid? exceptUserId = null);

    Task AddAsync(ClinicMembership membership);

    Task SaveChangesAsync();

    // Roda leitura e gravação numa transação serializável: duas operações simultâneas não conseguem,
    // juntas, deixar a clínica sem administrador. Um conflito vira InvalidOperationException (409).
    Task<T> InSerializableTransactionAsync<T>(Func<Task<T>> work);
}
