using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Services;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Professionals;

public sealed record GoogleCalendarStatus(
    bool Connected,
    string? GoogleAccountEmail,
    DateTime? ConnectedAt,
    string? GoogleCalendarId);

// Passo 1: gera o link do Google para a clínica autorizar a agenda dela.
public class StartGoogleCalendarConnectionUseCase
{
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IGoogleCalendarAuthorization _authorization;

    public StartGoogleCalendarConnectionUseCase(
        IProfessionalRepository professionalRepository,
        IGoogleCalendarAuthorization authorization)
    {
        _professionalRepository = professionalRepository;
        _authorization = authorization;
    }

    public async Task<string> ExecuteAsync(Guid professionalId, string redirectUri, string state)
    {
        if (!_authorization.IsConfigured)
            throw new InvalidOperationException(
                "O login com Google não está configurado (GoogleCalendar:ClientId e ClientSecret).");

        _ = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        return _authorization.BuildAuthorizationUrl(redirectUri, state);
    }
}

// Passo 2: o Google devolve o código; trocamos pelo acesso e guardamos criptografado.
public class CompleteGoogleCalendarConnectionUseCase
{
    // Agenda principal da conta conectada.
    public const string PrimaryCalendarId = "primary";

    private readonly IProfessionalRepository _professionalRepository;
    private readonly IGoogleCalendarConnectionRepository _connectionRepository;
    private readonly IGoogleCalendarAuthorization _authorization;
    private readonly ISecretProtector _secretProtector;
    private readonly TimeProvider _timeProvider;

    public CompleteGoogleCalendarConnectionUseCase(
        IProfessionalRepository professionalRepository,
        IGoogleCalendarConnectionRepository connectionRepository,
        IGoogleCalendarAuthorization authorization,
        ISecretProtector secretProtector,
        TimeProvider timeProvider)
    {
        _professionalRepository = professionalRepository;
        _connectionRepository = connectionRepository;
        _authorization = authorization;
        _secretProtector = secretProtector;
        _timeProvider = timeProvider;
    }

    public async Task<GoogleCalendarStatus> ExecuteAsync(
        Guid professionalId, string code, string redirectUri, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("O código de autorização do Google é obrigatório.");

        var professional = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        var result = await _authorization.ExchangeCodeAsync(code, redirectUri, cancellationToken);
        var encrypted = _secretProtector.Protect(result.RefreshToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var connection = await _connectionRepository.GetByProfessionalIdAsync(professionalId);

        if (connection is null)
        {
            connection = new GoogleCalendarConnection(professionalId, result.GoogleAccountEmail, encrypted, now);
            await _connectionRepository.AddAsync(connection);
        }
        else
        {
            connection.Update(result.GoogleAccountEmail, encrypted, now);
        }

        // Sem agenda escolhida, usa a principal da conta conectada.
        if (string.IsNullOrWhiteSpace(professional.GoogleCalendarId))
            professional.SetGoogleCalendarId(PrimaryCalendarId);

        await _connectionRepository.SaveChangesAsync();

        return new GoogleCalendarStatus(true, connection.GoogleAccountEmail, connection.ConnectedAt, professional.GoogleCalendarId);
    }
}

public class GetGoogleCalendarStatusUseCase
{
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IGoogleCalendarConnectionRepository _connectionRepository;

    public GetGoogleCalendarStatusUseCase(
        IProfessionalRepository professionalRepository,
        IGoogleCalendarConnectionRepository connectionRepository)
    {
        _professionalRepository = professionalRepository;
        _connectionRepository = connectionRepository;
    }

    public async Task<GoogleCalendarStatus> ExecuteAsync(Guid professionalId)
    {
        var professional = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        var connection = await _connectionRepository.GetByProfessionalIdAsync(professionalId);

        return new GoogleCalendarStatus(
            connection is not null,
            connection?.GoogleAccountEmail,
            connection?.ConnectedAt,
            professional.GoogleCalendarId);
    }
}

// Remove o acesso: apaga o token, desliga a agenda e avisa o Google (melhor esforço).
public class DisconnectGoogleCalendarUseCase
{
    private readonly IProfessionalRepository _professionalRepository;
    private readonly IGoogleCalendarConnectionRepository _connectionRepository;
    private readonly IGoogleCalendarAuthorization _authorization;
    private readonly ISecretProtector _secretProtector;

    public DisconnectGoogleCalendarUseCase(
        IProfessionalRepository professionalRepository,
        IGoogleCalendarConnectionRepository connectionRepository,
        IGoogleCalendarAuthorization authorization,
        ISecretProtector secretProtector)
    {
        _professionalRepository = professionalRepository;
        _connectionRepository = connectionRepository;
        _authorization = authorization;
        _secretProtector = secretProtector;
    }

    public async Task ExecuteAsync(Guid professionalId, CancellationToken cancellationToken = default)
    {
        var professional = await _professionalRepository.GetByIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");

        var connection = await _connectionRepository.GetByProfessionalIdAsync(professionalId)
            ?? throw new KeyNotFoundException("Este profissional não tem Google Agenda conectado.");

        var refreshToken = _secretProtector.Unprotect(connection.RefreshTokenEncrypted);

        _connectionRepository.Remove(connection);
        professional.SetGoogleCalendarId(null);
        await _connectionRepository.SaveChangesAsync();

        try
        {
            await _authorization.RevokeAsync(refreshToken, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // O acesso já saiu do sistema; a clínica ainda pode remover em myaccount.google.com.
        }
    }
}
