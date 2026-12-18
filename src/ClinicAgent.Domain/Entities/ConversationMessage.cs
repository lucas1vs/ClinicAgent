using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Domain.Entities;

// Mensagem visível ao paciente (dele ou do assistente). Chamadas internas de ferramentas não são guardadas
// aqui (as operações que alteram dados ficam em ToolExecution). O conteúdo é gravado já sem CPF, e-mail
// ou telefone.
public class ConversationMessage
{
    public const int MaxContentLength = 4000;
    public const int MaxExternalIdLength = 100;
    public const int FingerprintLength = 64;

    public Guid MessageId { get; private set; }
    public Guid ConversationId { get; private set; }

    // Ordem dentro da conversa (1, 2, 3...). Única por conversa.
    public int Sequence { get; private set; }

    public MessageRole Role { get; private set; }
    public string Content { get; private set; } = null!;
    public DateTime CreatedAt { get; private set; }

    // Id da mensagem no canal de origem (ex.: WhatsApp), para não processar a mesma mensagem duas vezes.
    public string? ExternalMessageId { get; private set; }

    // Só nas mensagens do paciente: estado do turno e HMAC do texto original (para recusar o mesmo id
    // com outro conteúdo sem guardar o texto original).
    public TurnStatus? TurnStatus { get; private set; }

    // Só nas respostas do assistente: a mensagem do paciente que esta resposta atende.
    public Guid? ReplyToMessageId { get; private set; }
    public string? ContentFingerprint { get; private set; }

    public Conversation Conversation { get; private set; } = null!;

    private ConversationMessage()
    {
    }

    public ConversationMessage(
        Guid conversationId,
        int sequence,
        MessageRole role,
        string content,
        DateTime createdAtUtc,
        string? externalMessageId = null,
        string? contentFingerprint = null,
        Guid? replyToMessageId = null)
    {
        if (conversationId == Guid.Empty)
            throw new ArgumentException("A conversa é obrigatória.");

        if (sequence <= 0)
            throw new ArgumentException("A ordem da mensagem deve ser positiva.");

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("A mensagem não pode ser vazia.");

        if (content.Length > MaxContentLength)
            throw new ArgumentException($"A mensagem pode ter no máximo {MaxContentLength} caracteres.");

        if (externalMessageId is { Length: > MaxExternalIdLength })
            throw new ArgumentException($"O id externo pode ter no máximo {MaxExternalIdLength} caracteres.");

        MessageId = Guid.NewGuid();
        ConversationId = conversationId;
        Sequence = sequence;
        Role = role;
        Content = content;
        CreatedAt = createdAtUtc;
        ExternalMessageId = string.IsNullOrWhiteSpace(externalMessageId) ? null : externalMessageId.Trim();

        if (role == MessageRole.Patient)
        {
            if (contentFingerprint is { Length: not FingerprintLength })
                throw new ArgumentException($"A impressão do conteúdo deve ter {FingerprintLength} caracteres.");

            TurnStatus = Enums.TurnStatus.Processing;
            ContentFingerprint = contentFingerprint;
        }
        else
        {
            ReplyToMessageId = replyToMessageId;
        }
    }

    public void SetTurnStatus(TurnStatus status)
    {
        if (Role != MessageRole.Patient)
            throw new InvalidOperationException("Só mensagens do paciente têm estado de turno.");

        TurnStatus = status;
    }
}
