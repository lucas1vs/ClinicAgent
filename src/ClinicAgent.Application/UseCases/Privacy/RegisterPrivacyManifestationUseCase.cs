using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Privacy;

public sealed record PrivacyManifestation(bool Accepted, int NoticeVersion, int PatientCount);

// O ÚNICO caminho que grava um aceite ou uma recusa. Só roda dentro de uma conversa, sobre a mensagem que o paciente acabou de
// mandar: clínica, contato e canal vêm da sessão; paciente, responsável e versão vêm do banco. O parâmetro
// accepts é só o que o modelo entendeu; quem decide é o texto do paciente (PrivacyAnswerDetector).
public sealed class RegisterPrivacyManifestationUseCase
{
    public const string UnclearMessage =
        "Nada foi registrado: a mensagem do paciente não é um aceite ou uma recusa explícita.";

    private readonly PrivacyConsentService _consent;
    private readonly IPrivacyRepository _privacyRepository;
    private readonly IConversationRepository _conversationRepository;
    private readonly TimeProvider _timeProvider;

    public RegisterPrivacyManifestationUseCase(
        PrivacyConsentService consent,
        IPrivacyRepository privacyRepository,
        IConversationRepository conversationRepository,
        TimeProvider timeProvider)
    {
        _consent = consent;
        _privacyRepository = privacyRepository;
        _conversationRepository = conversationRepository;
        _timeProvider = timeProvider;
    }

    public async Task<PrivacyManifestation> ExecuteAsync(AssistantSession session, Guid patientMessageId, bool accepts)
    {
        ArgumentNullException.ThrowIfNull(session);

        var conversation = await _conversationRepository.GetByClinicAndContactAsync(session.ClinicId, session.ContactId)
            ?? throw new KeyNotFoundException("Conversa não encontrada.");
        var message = await _conversationRepository.GetMessageByIdAsync(patientMessageId);

        // Só a mensagem que está sendo tratada agora serve de evidência.
        if (message is null || message.Role != MessageRole.Patient ||
            message.ConversationId != conversation.ConversationId ||
            conversation.ProcessingMessageId != message.MessageId)
            throw new InvalidOperationException("Não há mensagem do paciente que comprove a manifestação.");

        // Repetição da mesma mensagem: devolve o que já foi gravado.
        var recorded = await FindRecordedAsync(_privacyRepository, message.MessageId);

        if (recorded is not null)
            return recorded.Accepted == accepts ? recorded : throw new InvalidOperationException(UnclearMessage);

        var situation = await _consent.GetSituationAsync(session.ClinicId, session.ContactId);
        var awaiting = situation.AwaitingIn(conversation.ConversationId);

        if (awaiting.Count == 0)
            throw new InvalidOperationException("Não há aviso de privacidade apresentado esperando resposta.");

        var answer = await _consent.ReadAnswerAsync(situation, message);

        if (!answer.IsExplicit || (answer.Kind == PrivacyAnswerKind.Accept) != accepts)
            throw new InvalidOperationException(UnclearMessage);

        var notice = situation.Notice!;

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var subject in awaiting)
        {
            if (accepts)
            {
                await _privacyRepository.AddAcceptanceAsync(new PrivacyAcceptance(
                    subject.Request!, notice, subject.Relationship, session.ContactId, session.Channel,
                    message, answer.Phrase!, nowUtc));
                subject.Request!.MarkAccepted();
            }
            else
            {
                await _privacyRepository.AddRefusalAsync(new PrivacyRefusal(
                    subject.Request!, notice, subject.Relationship, session.ContactId, session.Channel,
                    message, answer.Phrase!, nowUtc));
                subject.Request!.MarkRefused();
            }
        }

        // Todos os pacientes da resposta numa gravação só: ou ficam todos registrados, ou nenhum.
        await _privacyRepository.SaveChangesAsync();

        return new PrivacyManifestation(accepts, notice.Version, awaiting.Count);
    }

    // O que o banco diz sobre uma mensagem. Também usado na verificação de resultado desconhecido.
    public static async Task<PrivacyManifestation?> FindRecordedAsync(IPrivacyRepository repository, Guid patientMessageId)
    {
        var acceptances = await repository.ListAcceptancesByEvidenceAsync(patientMessageId);

        if (acceptances.Count > 0)
            return new PrivacyManifestation(true, acceptances[0].Notice.Version, acceptances.Count);

        var refusals = await repository.ListRefusalsByEvidenceAsync(patientMessageId);

        return refusals.Count == 0
            ? null
            : new PrivacyManifestation(false, refusals[0].Notice.Version, refusals.Count);
    }
}
