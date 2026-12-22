using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Services.Privacy;

// Um paciente sem aceite da versão vigente, e o pedido já apresentado (se houver).
public sealed record PendingPrivacySubject(Patient Patient, PatientRelationship Relationship, PrivacyConsentRequest? Request);

// Notice: versão vigente da clínica. Declarant: quem está falando, quando dá para saber. IdentityUnclear: não dá
// para saber, e há aceite pendente entre os cadastros deste telefone.
public sealed record PrivacySituation(
    PrivacyNotice? Notice, Patient? Declarant, IReadOnlyList<PendingPrivacySubject> Pending, bool IdentityUnclear = false)
{
    public bool IsAccepted => Notice is not null && Declarant is not null && Pending.Count == 0;

    // Pedidos já apresentados nesta conversa a esta pessoa, esperando a resposta.
    public IReadOnlyList<PendingPrivacySubject> AwaitingIn(Guid conversationId) => Pending
        .Where(s => s.Request is { Status: PrivacyRequestStatus.Awaiting } request &&
                    request.ConversationId == conversationId &&
                    request.DeclarantPatientId == Declarant!.PatientId)
        .ToList();
}

// Descobre, só com dados do servidor, qual aviso vale, quem está falando e em nome de quem pode responder.
public sealed class PrivacyConsentService
{
    private readonly IPrivacyRepository _privacyRepository;
    private readonly IPatientContactAuthorizationRepository _authorizationRepository;
    private readonly IConversationRepository _conversationRepository;
    private readonly TimeProvider _timeProvider;

    public PrivacyConsentService(
        IPrivacyRepository privacyRepository,
        IPatientContactAuthorizationRepository authorizationRepository,
        IConversationRepository conversationRepository,
        TimeProvider timeProvider)
    {
        _privacyRepository = privacyRepository;
        _authorizationRepository = authorizationRepository;
        _conversationRepository = conversationRepository;
        _timeProvider = timeProvider;
    }

    public async Task<PrivacySituation> GetSituationAsync(Guid clinicId, Guid contactId)
    {
        var notice = await _privacyRepository.GetCurrentNoticeAsync(clinicId);

        // Conteúdo alterado fora do sistema não é apresentado nem aceito.
        if (notice is null || !notice.HasIntactContent)
            return new PrivacySituation(null, null, []);

        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var authorizations = (await _authorizationRepository.ListAuthorizationsAsync(contactId))
            .Where(a => a.Patient.ClinicId == clinicId && a.Patient.IsActive)
            .ToList();

        // Quem fala é o adulto dono do telefone. Se dois adultos se cadastraram com o mesmo número, não dá para
        // saber qual deles respondeu: ninguém é presumido e a pendência continua.
        var owners = authorizations
            .Where(a => a.RequestedByContactId is null && !a.Patient.IsMinor(today))
            .Select(a => a.Patient)
            .ToList();

        if (owners is not [var declarant])
        {
            var patientIds = authorizations.Select(a => a.PatientId).Distinct().ToList();
            var covered = await ListAcceptedAsync(notice, patientIds);

            return new PrivacySituation(notice, null, [], IdentityUnclear: covered.Count < patientIds.Count);
        }

        var guardianships = (await _privacyRepository.ListGuardianshipsAsync(declarant.PatientId))
            .ToDictionary(g => g.DependentPatientId, g => g.Relationship);

        var subjects = new List<(Patient Patient, PatientRelationship Relationship)>
        {
            (declarant, PatientRelationship.Self)
        };

        // Dependentes: só os menores de quem esta pessoa é a responsável legal cadastrada.
        subjects.AddRange(authorizations
            .Where(a => a.PatientId != declarant.PatientId &&
                        a.Patient.IsMinor(today) &&
                        guardianships.ContainsKey(a.PatientId))
            .Select(a => (a.Patient, guardianships[a.PatientId])));

        var ids = subjects.Select(s => s.Patient.PatientId).ToList();
        var accepted = await ListAcceptedAsync(notice, ids);
        var requests = (await _privacyRepository.ListRequestsAsync(notice.PrivacyNoticeId, ids))
            .ToDictionary(r => r.PatientId);

        return new PrivacySituation(notice, declarant, subjects
            .Where(s => !accepted.Contains(s.Patient.PatientId))
            .Select(s => new PendingPrivacySubject(
                s.Patient, s.Relationship, requests.GetValueOrDefault(s.Patient.PatientId)))
            .ToList());
    }

    private async Task<HashSet<Guid>> ListAcceptedAsync(PrivacyNotice notice, IReadOnlyCollection<Guid> patientIds) =>
        (await _privacyRepository.ListAcceptancesAsync(notice.PrivacyNoticeId, patientIds))
            .Where(a => a.Covers(notice))
            .Select(a => a.PatientId)
            .ToHashSet();

    // Lê a mensagem do paciente como resposta aos pedidos em espera nesta conversa.
    public async Task<PrivacyAnswer> ReadAnswerAsync(PrivacySituation situation, ConversationMessage message)
    {
        var awaiting = situation.AwaitingIn(message.ConversationId);

        if (awaiting.Count == 0)
            return PrivacyAnswer.None;

        var previous = await _conversationRepository.GetLastAssistantMessageBeforeAsync(message.ConversationId, message.Sequence);
        var answersPrompt = previous is not null && awaiting.Any(s => s.Request!.PromptMessageId == previous.MessageId);

        // Um "aceito" sozinho só vale se a mensagem anterior tratou apenas do aviso. Se ela também ofereceu um
        // horário, por exemplo, a resposta não é clara: nada é registrado e o paciente recebe o lembrete.
        var onlyPrivacy = answersPrompt &&
                          PrivacyTexts.ReadPromptContext(previous!.Content) == PrivacyPromptContext.OnlyPrivacy;
        var answer = PrivacyAnswerDetector.Detect(message.Content, onlyPrivacy);

        if (answer.IsExplicit || !answersPrompt || onlyPrivacy)
            return answer;

        var unconfirmed = PrivacyAnswerDetector.Detect(message.Content, answersPrompt: true);
        return unconfirmed.IsExplicit ? PrivacyAnswer.Unclear : unconfirmed;
    }
}
