using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Etapa em que está o pedido de manifestação de um paciente sobre uma versão do aviso. Fica no banco para uma
// conversa interrompida continuar do mesmo ponto. Não é o aceite: o aceite é um PrivacyAcceptance.
public class PrivacyConsentRequest
{
    public Guid PrivacyConsentRequestId { get; private set; }
    public Guid ClinicId { get; private set; }
    public Guid PatientId { get; private set; }
    public Guid PrivacyNoticeId { get; private set; }

    // De quem se espera a resposta: o próprio paciente ou o responsável legal.
    public Guid DeclarantPatientId { get; private set; }

    public Guid ConversationId { get; private set; }

    // Mensagem do assistente que apresentou o aviso, e a última que pediu a resposta (muda num lembrete).
    public Guid NoticeMessageId { get; private set; }
    public Guid PromptMessageId { get; private set; }

    public PrivacyRequestStatus Status { get; private set; }
    public DateTime PresentedAt { get; private set; }

    // Última recusa. Continua gravada se o paciente mudar de ideia depois.
    public DateTime? RefusedAt { get; private set; }
    public Guid? RefusalMessageId { get; private set; }

    private PrivacyConsentRequest()
    {
    }

    public PrivacyConsentRequest(
        Guid patientId, PrivacyNotice notice, Guid declarantPatientId,
        Guid conversationId, Guid noticeMessageId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(notice);

        if (patientId == Guid.Empty || declarantPatientId == Guid.Empty)
            throw new ArgumentException("O paciente e quem deve responder são obrigatórios.");

        PrivacyConsentRequestId = Guid.NewGuid();
        ClinicId = notice.ClinicId;
        PatientId = patientId;
        PrivacyNoticeId = notice.PrivacyNoticeId;
        Present(declarantPatientId, conversationId, noticeMessageId, nowUtc);
    }

    // O aviso foi mostrado (de novo): volta a esperar resposta.
    public void Present(Guid declarantPatientId, Guid conversationId, Guid noticeMessageId, DateTime nowUtc)
    {
        if (Status == PrivacyRequestStatus.Accepted)
            throw new InvalidOperationException("Esta versão do aviso já foi aceita.");

        if (conversationId == Guid.Empty || noticeMessageId == Guid.Empty)
            throw new ArgumentException("A conversa e a mensagem do aviso são obrigatórias.");

        DeclarantPatientId = declarantPatientId;
        ConversationId = conversationId;
        NoticeMessageId = noticeMessageId;
        PromptMessageId = noticeMessageId;
        PresentedAt = nowUtc;
        Status = PrivacyRequestStatus.Awaiting;
    }

    public void Remind(Guid promptMessageId)
    {
        EnsureAwaiting();
        PromptMessageId = promptMessageId;
    }

    public void MarkAccepted()
    {
        EnsureAwaiting();
        Status = PrivacyRequestStatus.Accepted;
    }

    public void MarkRefused(Guid messageId, DateTime refusedAtUtc)
    {
        EnsureAwaiting();
        Status = PrivacyRequestStatus.Refused;
        RefusedAt = refusedAtUtc;
        RefusalMessageId = messageId;
    }

    private void EnsureAwaiting()
    {
        if (Status != PrivacyRequestStatus.Awaiting)
            throw new InvalidOperationException("Não há aviso de privacidade esperando resposta.");
    }
}
