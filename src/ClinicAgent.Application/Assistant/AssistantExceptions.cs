namespace ClinicAgent.Application.Assistant;

// O modelo de IA não respondeu (Ollama desligado, modelo inexistente, tempo esgotado) ou a IA não
// está configurada. A API responde 503.
public sealed class AssistantUnavailableException : Exception
{
    public AssistantUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public enum AssistantModelFailure
{
    // Fora do ar, ainda iniciando ou caiu no meio da resposta.
    Unavailable,
    ModelNotInstalled,
    Timeout,

    // Respondeu, mas a resposta não serve: vazia, cortada ou malformada.
    InvalidResponse
}

// Falha do modelo, já traduzida pelo provedor. A mensagem é para quem opera o sistema (log) e nunca traz o que o
// paciente ou o modelo escreveu.
public sealed class AssistantModelException : Exception
{
    public AssistantModelFailure Failure { get; }

    public AssistantModelException(AssistantModelFailure failure, string message) : base(message)
    {
        Failure = failure;
    }
}

// Conflito de concorrência na conversa (outra mensagem sendo processada, mesmo id com outro conteúdo).
// A API responde 409.
public sealed class ConversationConflictException : InvalidOperationException
{
    public const string ConcurrentMessage =
        "Outra mensagem desta conversa está sendo processada. Tente de novo em instantes.";

    public ConversationConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public ConversationConflictException(Exception innerException)
        : base(ConcurrentMessage, innerException)
    {
    }
}
