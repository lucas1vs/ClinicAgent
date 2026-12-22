using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IUserSessionRepository
{
    Task<UserSession?> GetByIdAsync(Guid sessionId);

    // Token com a sessão carregada.
    Task<RefreshToken?> GetTokenByHashAsync(string tokenHash);

    Task AddAsync(UserSession session);

    Task AddTokenAsync(RefreshToken token);

    Task RevokeAsync(Guid sessionId, DateTime nowUtc);

    // clinicId nulo = todas as clínicas do usuário; exceptSessionId preserva a sessão atual.
    Task RevokeAllAsync(Guid userId, Guid? clinicId, DateTime nowUtc, Guid? exceptSessionId = null);

    // Devolve false se outra requisição trocou o mesmo token ao mesmo tempo (nada é gravado).
    Task<bool> TrySaveRotationAsync();

    Task SaveChangesAsync();

    // Apaga sessões vencidas antes da data, com os tokens delas.
    Task<int> DeleteExpiredBeforeAsync(DateTime cutoffUtc);
}
