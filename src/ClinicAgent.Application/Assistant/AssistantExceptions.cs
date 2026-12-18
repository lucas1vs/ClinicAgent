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
