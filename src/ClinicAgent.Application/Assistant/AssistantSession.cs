namespace ClinicAgent.Application.Assistant;

// Quem está conversando. Vem do servidor (telefone já identificado), nunca do LLM:
// assim a IA não consegue agir em nome de outro contato ou de outra clínica.
public sealed record AssistantSession(Guid ClinicId, Guid ContactId);
