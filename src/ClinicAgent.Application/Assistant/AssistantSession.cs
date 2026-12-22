using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.Assistant;

// Quem está conversando. Vem do servidor (telefone já identificado), nunca do LLM:
// assim a IA não consegue agir em nome de outro contato ou de outra clínica.
// Channel: por onde a mensagem chegou. Hoje só existe a rota de demonstração; o webhook do WhatsApp informará o dele.
public sealed record AssistantSession(
    Guid ClinicId, Guid ContactId, ConversationChannel Channel = ConversationChannel.DevelopmentChat);
