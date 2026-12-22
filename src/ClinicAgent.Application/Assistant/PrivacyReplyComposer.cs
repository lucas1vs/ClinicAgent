using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Services.Privacy;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

// ModelText: texto do modelo, sem afirmações falsas sobre o aceite. Official: texto fixo do sistema, anexado
// depois dele. OnReplyCreated: marca o aviso como apresentado, na mesma gravação da resposta. NeedsIdentification:
// a conversa deve ir para a clínica, porque não dá para saber quem está falando.
public sealed record PrivacyReply(
    string ModelText, string? Official, Func<Guid, Task>? OnReplyCreated, bool NeedsIdentification = false);

// Acrescenta à resposta do assistente o que o servidor tem a dizer sobre o aviso de privacidade. Apresentar o
// aviso não depende de o modelo lembrar: se falta o aceite e ele ainda não foi mostrado, entra na resposta.
public sealed class PrivacyReplyComposer
{
    // Limite de pessoas por apresentação, para caber na mensagem. As outras entram na próxima.
    private const int MaxSubjectsPerNotice = 5;

    private readonly PrivacyConsentService _consent;
    private readonly IPrivacyRepository _privacyRepository;
    private readonly IConversationRepository _conversationRepository;
    private readonly TimeProvider _timeProvider;

    public PrivacyReplyComposer(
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

    // O que a mensagem do paciente responde ao aviso, segundo o código.
    public async Task<PrivacyAnswer> ReadAnswerAsync(AssistantSession session, ConversationMessage message) =>
        await _consent.ReadAnswerAsync(await _consent.GetSituationAsync(session.ClinicId, session.ContactId), message);

    // O paciente pediu o aviso, ou respondeu a ele, mas não dá para saber quem ele é: a resposta não vale para
    // ninguém, e só a clínica pode resolver. Só lê: não grava aceite nem recusa e não muda nenhuma solicitação.
    public async Task<bool> NeedsIdentificationAsync(
        AssistantSession session, Conversation conversation, ConversationMessage message)
    {
        // O mais barato primeiro: quase nenhuma mensagem é sobre o aviso.
        var asksForNotice = PrivacyAnswerDetector.AsksForNotice(message.Content);

        if (!asksForNotice && !PrivacyAnswerDetector.Detect(message.Content, answersPrompt: true).IsExplicit)
            return false;

        var situation = await _consent.GetSituationAsync(session.ClinicId, session.ContactId);

        if (!situation.IdentityUnclear)
            return false;

        if (asksForNotice)
            return true;

        var context = await ReadPromptContextAsync(message);

        // Sem o aviso nem a explicação antes, não há a que responder: a resposta do assistente vai explicar.
        if (context == PrivacyPromptContext.None && !IdentityExplained(conversation, situation.Notice!))
            return false;

        // Quem cita o aviso ("não aceito o aviso") responde em qualquer ponto depois disso. Um "não aceito" sozinho só
        // conta se a mensagem anterior tratou só do aviso. Na dúvida não encaminha: ComposeAsync pede para esclarecer.
        return PrivacyAnswerDetector.Detect(
            message.Content, answersPrompt: context == PrivacyPromptContext.OnlyPrivacy).IsExplicit;
    }

    private async Task<PrivacyPromptContext> ReadPromptContextAsync(ConversationMessage message)
    {
        var previous = await _conversationRepository.GetLastAssistantMessageBeforeAsync(message.ConversationId, message.Sequence);
        return PrivacyTexts.ReadPromptContext(previous?.Content);
    }

    // Uma explicação por versão do aviso.
    private static bool IdentityExplained(Conversation conversation, PrivacyNotice notice) =>
        conversation.IdentityUnclearNotifiedAt >= notice.PublishedAt;

    // operationCompleted: alguma operação foi concluída nesta mensagem (uma consulta marcada, por exemplo).
    public async Task<PrivacyReply> ComposeAsync(
        AssistantSession session, Clinic clinic, Conversation conversation, ConversationMessage message,
        string modelText, bool noticeRequested, bool operationCompleted)
    {
        var situation = await _consent.GetSituationAsync(session.ClinicId, session.ContactId);

        if (situation.IsAccepted)
            return new PrivacyReply(
                modelText, noticeRequested ? PrivacyTexts.Show(clinic.Name, situation.Notice!) : null, null);

        var (text, claimed) = PrivacyTexts.RemoveFalseClaims(modelText);

        if (situation.IdentityUnclear)
        {
            if (noticeRequested)
                return new PrivacyReply(text, null, null, NeedsIdentification: true);

            // Explica uma vez por versão do aviso. Nenhum paciente é escolhido nem alterado.
            if (!IdentityExplained(conversation, situation.Notice!))
                return new PrivacyReply(text, PrivacyTexts.IdentityUnclearReply, _ =>
                {
                    conversation.MarkIdentityUnclearNotified(_timeProvider.GetUtcNow().UtcDateTime);
                    return Task.CompletedTask;
                });

            // Um "aceito" que podia ser sobre o aviso ou sobre a consulta, e que não marcou nada.
            if (!operationCompleted &&
                PrivacyAnswerDetector.Detect(message.Content, answersPrompt: true).IsExplicit &&
                await ReadPromptContextAsync(message) == PrivacyPromptContext.Mixed)
                return new PrivacyReply(text, PrivacyTexts.IdentityClarifyReply, null);
        }

        if (situation.Notice is null || situation.Declarant is null)
        {
            var shown = noticeRequested && situation.Notice is not null
                ? PrivacyTexts.Show(clinic.Name, situation.Notice)
                : null;
            return new PrivacyReply(text, claimed ? Join(PrivacyTexts.NotRecordedReply, shown) : shown, null);
        }

        var conversationId = message.ConversationId;
        var awaiting = situation.AwaitingIn(conversationId);

        // Quem recusou só vê o aviso de novo se pedir.
        var toPresent = situation.Pending
            .Where(s => noticeRequested || s.Request?.Status != PrivacyRequestStatus.Refused)
            .OrderBy(s => awaiting.Contains(s))
            .Take(MaxSubjectsPerNotice)
            .ToList();

        if (toPresent.Count > 0 && (noticeRequested || toPresent.Any(s => !awaiting.Contains(s))))
            return new PrivacyReply(text, PrivacyTexts.Present(clinic.Name, situation.Notice, toPresent),
                replyId => PresentAsync(situation, toPresent, conversationId, replyId));

        var answer = await _consent.ReadAnswerAsync(situation, message);

        // Resposta que não foi clara, ou clara mas que não chegou a ser gravada: diz que falta e como responder.
        // Se a mensagem concluiu uma operação (um "aceito" que marcou a consulta), ela não era sobre o aviso.
        if (awaiting.Count > 0 &&
            (claimed || answer.IsExplicit || (answer.Kind == PrivacyAnswerKind.Unclear && !operationCompleted)))
            return new PrivacyReply(text, PrivacyTexts.Reminder, replyId =>
            {
                foreach (var subject in awaiting)
                    subject.Request!.Remind(replyId);

                return Task.CompletedTask;
            });

        return new PrivacyReply(text, claimed ? PrivacyTexts.NotRecordedReply : null, null);
    }

    private async Task PresentAsync(
        PrivacySituation situation, IReadOnlyList<PendingPrivacySubject> subjects, Guid conversationId, Guid replyId)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var declarantId = situation.Declarant!.PatientId;

        foreach (var subject in subjects)
        {
            if (subject.Request is not null)
                subject.Request.Present(declarantId, conversationId, replyId, nowUtc);
            else
                await _privacyRepository.AddRequestAsync(new PrivacyConsentRequest(
                    subject.Patient.PatientId, situation.Notice!, declarantId, conversationId, replyId, nowUtc));
        }
    }

    private static string Join(string first, string? second) => second is null ? first : $"{first}\n\n{second}";
}
