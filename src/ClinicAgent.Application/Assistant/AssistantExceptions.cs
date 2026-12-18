namespace ClinicAgent.Application.Assistant;

// O modelo de IA não respondeu (Ollama desligado, modelo inexistente, tempo esgotado) ou a IA não
// está configurada. A API responde 503; nada da interação é gravado.
public sealed class AssistantUnavailableException : Exception
{
    public AssistantUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

// Duas mensagens da mesma conversa foram gravadas ao mesmo tempo. A API responde 409.
public sealed class ConversationConflictException : InvalidOperationException
{
    public ConversationConflictException(Exception innerException)
        : base("Outra mensagem desta conversa está sendo processada. Tente de novo em instantes.", innerException)
    {
    }
}
