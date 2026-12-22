using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Auth;

public sealed record AuthResult(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    DateTime SessionExpiresAt,
    Guid UserId,
    Guid ClinicId,
    ClinicRole Role);

public class LoginUseCase
{
    // Mesma mensagem para todos os motivos: não revela se o e-mail ou a clínica existem.
    public const string FailureMessage = "E-mail, senha ou clínica inválidos.";

    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly IUserSessionRepository _sessions;
    private readonly IAccessTokenIssuer _accessTokens;
    private readonly IRefreshTokenGenerator _refreshTokens;
    private readonly SessionOptions _options;
    private readonly TimeProvider _timeProvider;

    public LoginUseCase(
        IUserAccountService accounts,
        IClinicMembershipRepository memberships,
        IUserSessionRepository sessions,
        IAccessTokenIssuer accessTokens,
        IRefreshTokenGenerator refreshTokens,
        SessionOptions options,
        TimeProvider timeProvider)
    {
        _accounts = accounts;
        _memberships = memberships;
        _sessions = sessions;
        _accessTokens = accessTokens;
        _refreshTokens = refreshTokens;
        _options = options;
        _timeProvider = timeProvider;
    }

    public async Task<AuthResult> ExecuteAsync(string email, string password, Guid clinicId)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password) || clinicId == Guid.Empty)
            throw new ArgumentException("Informe e-mail, senha e clínica.");

        var user = await _accounts.CheckCredentialsAsync(email, password)
            ?? throw new AuthenticationFailedException(FailureMessage);

        var membership = await _memberships.GetUsableAsync(user.UserId, clinicId)
            ?? throw new AuthenticationFailedException(FailureMessage);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var session = new UserSession(user.UserId, clinicId, nowUtc, _options.Lifetime);
        var refreshToken = _refreshTokens.Generate();

        await _sessions.AddAsync(session);
        await _sessions.AddTokenAsync(new RefreshToken(session.UserSessionId, _refreshTokens.Hash(refreshToken), nowUtc));
        await _sessions.SaveChangesAsync();

        var access = _accessTokens.Issue(new AccessTokenData(
            user.UserId, user.FullName, clinicId, membership.Role, session.UserSessionId));

        return new AuthResult(
            access.Value, access.ExpiresAt, refreshToken, session.ExpiresAt, user.UserId, clinicId, membership.Role);
    }
}

// Troca o refresh token por um novo par. Cada token vale uma vez só.
public class RefreshSessionUseCase
{
    public const string FailureMessage = "Sessão inválida ou expirada. Entre de novo.";

    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly IUserSessionRepository _sessions;
    private readonly IAccessTokenIssuer _accessTokens;
    private readonly IRefreshTokenGenerator _refreshTokens;
    private readonly TimeProvider _timeProvider;

    public RefreshSessionUseCase(
        IUserAccountService accounts,
        IClinicMembershipRepository memberships,
        IUserSessionRepository sessions,
        IAccessTokenIssuer accessTokens,
        IRefreshTokenGenerator refreshTokens,
        TimeProvider timeProvider)
    {
        _accounts = accounts;
        _memberships = memberships;
        _sessions = sessions;
        _accessTokens = accessTokens;
        _refreshTokens = refreshTokens;
        _timeProvider = timeProvider;
    }

    public async Task<AuthResult> ExecuteAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw Failure();

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var current = await _sessions.GetTokenByHashAsync(_refreshTokens.Hash(refreshToken)) ?? throw Failure();
        var session = current.Session;

        if (!session.IsActive(nowUtc))
            throw Failure();

        // Token já trocado: alguém tem uma cópia. Encerra a sessão inteira, para os dois lados.
        if (current.UsedAt is not null)
        {
            await _sessions.RevokeAsync(session.UserSessionId, nowUtc);
            throw Failure();
        }

        // Papel e associação são relidos: a sessão não sobrevive à desativação.
        var user = await _accounts.FindByIdAsync(session.UserId);
        var membership = await _memberships.GetUsableAsync(session.UserId, session.ClinicId);

        if (user is null || membership is null)
        {
            await _sessions.RevokeAsync(session.UserSessionId, nowUtc);
            throw Failure();
        }

        var next = _refreshTokens.Generate();
        current.MarkUsed(nowUtc);
        await _sessions.AddTokenAsync(new RefreshToken(session.UserSessionId, _refreshTokens.Hash(next), nowUtc));

        // Duas renovações simultâneas com o mesmo token também contam como reutilização.
        if (!await _sessions.TrySaveRotationAsync())
        {
            await _sessions.RevokeAsync(session.UserSessionId, nowUtc);
            throw Failure();
        }

        var access = _accessTokens.Issue(new AccessTokenData(
            user.UserId, user.FullName, session.ClinicId, membership.Role, session.UserSessionId));

        return new AuthResult(
            access.Value, access.ExpiresAt, next, session.ExpiresAt, user.UserId, session.ClinicId, membership.Role);
    }

    private static AuthenticationFailedException Failure() => new(FailureMessage);
}

// Confere, a cada requisição, se o que o token diz ainda vale no banco. É o que faz logout, desativação
// e troca de papel terem efeito na hora, sem esperar o token de acesso vencer.
public class ValidateSessionUseCase
{
    private readonly IUserSessionRepository _sessions;
    private readonly IClinicMembershipRepository _memberships;
    private readonly TimeProvider _timeProvider;

    public ValidateSessionUseCase(
        IUserSessionRepository sessions, IClinicMembershipRepository memberships, TimeProvider timeProvider)
    {
        _sessions = sessions;
        _memberships = memberships;
        _timeProvider = timeProvider;
    }

    public async Task<bool> ExecuteAsync(Guid userId, Guid clinicId, ClinicRole role, Guid sessionId)
    {
        var session = await _sessions.GetByIdAsync(sessionId);

        if (session is null ||
            session.UserId != userId ||
            session.ClinicId != clinicId ||
            !session.IsActive(_timeProvider.GetUtcNow().UtcDateTime))
            return false;

        var membership = await _memberships.GetUsableAsync(userId, clinicId);

        return membership is not null && membership.Role == role;
    }
}

public class LogoutUseCase
{
    private readonly IUserSessionRepository _sessions;
    private readonly ICurrentUser _currentUser;
    private readonly TimeProvider _timeProvider;

    public LogoutUseCase(IUserSessionRepository sessions, ICurrentUser currentUser, TimeProvider timeProvider)
    {
        _sessions = sessions;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    // everywhere = encerra todas as sessões do usuário, em todos os aparelhos e clínicas.
    public Task ExecuteAsync(bool everywhere = false)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        return everywhere
            ? _sessions.RevokeAllAsync(_currentUser.UserId, clinicId: null, nowUtc)
            : _sessions.RevokeAsync(_currentUser.SessionId, nowUtc);
    }
}

// Troca da própria senha. As outras sessões do usuário são encerradas.
public class ChangePasswordUseCase
{
    private readonly IUserAccountService _accounts;
    private readonly IUserSessionRepository _sessions;
    private readonly ICurrentUser _currentUser;
    private readonly TimeProvider _timeProvider;

    public ChangePasswordUseCase(
        IUserAccountService accounts,
        IUserSessionRepository sessions,
        ICurrentUser currentUser,
        TimeProvider timeProvider)
    {
        _accounts = accounts;
        _sessions = sessions;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task ExecuteAsync(string currentPassword, string newPassword)
    {
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
            throw new ArgumentException("Informe a senha atual e a nova.");

        if (currentPassword == newPassword)
            throw new ArgumentException("A nova senha deve ser diferente da atual.");

        await _accounts.ChangePasswordAsync(_currentUser.UserId, currentPassword, newPassword);

        await _sessions.RevokeAllAsync(
            _currentUser.UserId, clinicId: null, _timeProvider.GetUtcNow().UtcDateTime, _currentUser.SessionId);
    }
}

// Rotina automática: sessões vencidas há mais de 30 dias não servem para mais nada.
public class PurgeExpiredSessionsUseCase
{
    private static readonly TimeSpan KeepAfterExpiration = TimeSpan.FromDays(30);

    private readonly IUserSessionRepository _sessions;
    private readonly TimeProvider _timeProvider;

    public PurgeExpiredSessionsUseCase(IUserSessionRepository sessions, TimeProvider timeProvider)
    {
        _sessions = sessions;
        _timeProvider = timeProvider;
    }

    public Task<int> ExecuteAsync() =>
        _sessions.DeleteExpiredBeforeAsync(_timeProvider.GetUtcNow().UtcDateTime - KeepAfterExpiration);
}
