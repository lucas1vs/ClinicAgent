using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Abstractions.Security;

public sealed record UserAccount(
    Guid UserId,
    string Email,
    string FullName,
    bool IsActive,
    // Senha definida por outra pessoa (administrador ou configuração), ainda não trocada pelo usuário.
    bool HasTemporaryPassword);

// Usuários e senhas. Implementado com o ASP.NET Core Identity na Infrastructure.
public interface IUserAccountService
{
    // Confere a senha, contando tentativas erradas e respeitando o bloqueio temporário.
    // Devolve null para qualquer falha (inexistente, inativo, bloqueado, senha errada), sem dizer qual.
    Task<UserAccount?> CheckCredentialsAsync(string email, string password);

    Task<UserAccount?> FindByIdAsync(Guid userId);

    Task<UserAccount?> FindByEmailAsync(string email);

    // Lança ArgumentException (senha fraca, e-mail inválido) ou InvalidOperationException (e-mail em uso).
    Task<UserAccount> CreateAsync(string email, string fullName, string password);

    // Lança ArgumentException se a senha atual estiver errada ou a nova for fraca.
    Task ChangePasswordAsync(Guid userId, string currentPassword, string newPassword);
}

public sealed record AccessTokenData(Guid UserId, string Name, Guid ClinicId, ClinicRole Role, Guid SessionId);

public sealed record AccessToken(string Value, DateTime ExpiresAt);

public interface IAccessTokenIssuer
{
    AccessToken Issue(AccessTokenData data);
}

public interface IRefreshTokenGenerator
{
    // Token aleatório para o cliente.
    string Generate();

    // Hash guardado no banco.
    string Hash(string token);
}

public sealed class SessionOptions
{
    // Duração máxima da sessão a partir do login.
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromDays(7);
}

// Login, renovação ou token recusado (HTTP 401). A mensagem é sempre genérica.
public sealed class AuthenticationFailedException(string message) : Exception(message);
