using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.UseCases.Privacy;

// Publica uma nova versão do aviso da clínica. A anterior vira histórico, e quem a aceitou volta a ficar pendente.
public sealed class PublishPrivacyNoticeUseCase
{
    private readonly IPrivacyRepository _privacyRepository;
    private readonly TimeProvider _timeProvider;

    public PublishPrivacyNoticeUseCase(IPrivacyRepository privacyRepository, TimeProvider timeProvider)
    {
        _privacyRepository = privacyRepository;
        _timeProvider = timeProvider;
    }

    public async Task<PrivacyNotice> ExecuteAsync(Guid clinicId, string content, Guid publishedByUserId)
    {
        var current = await _privacyRepository.GetCurrentNoticeAsync(clinicId);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var notice = new PrivacyNotice(clinicId, (current?.Version ?? 0) + 1, content, publishedByUserId, nowUtc);

        // Republicar o mesmo texto só criaria pendências à toa. (Se o texto gravado foi adulterado, não é o mesmo.)
        if (current is { HasIntactContent: true } && current.ContentHash == notice.ContentHash)
            throw new InvalidOperationException("Este texto já é a versão vigente do aviso.");

        await _privacyRepository.PublishAsync(current, notice, nowUtc);
        return notice;
    }
}
