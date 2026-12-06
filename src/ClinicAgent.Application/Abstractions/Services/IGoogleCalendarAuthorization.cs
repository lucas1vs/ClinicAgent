namespace ClinicAgent.Application.Abstractions.Services;

public sealed record GoogleAuthorizationResult(string GoogleAccountEmail, string RefreshToken);

// Fluxo de login do Google para a clínica autorizar o acesso à agenda dela.
public interface IGoogleCalendarAuthorization
{
    bool IsConfigured { get; }

    // URL da tela de consentimento do Google.
    string BuildAuthorizationUrl(string redirectUri, string state);

    // Troca o código devolvido pelo Google pelo acesso permanente (refresh token).
    Task<GoogleAuthorizationResult> ExchangeCodeAsync(
        string code, string redirectUri, CancellationToken cancellationToken = default);

    // Avisa o Google que o acesso foi removido (melhor esforço).
    Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default);
}

// Criptografia de segredos guardados no banco (ex.: refresh token do Google).
public interface ISecretProtector
{
    string Protect(string plainText);

    string Unprotect(string protectedText);
}
