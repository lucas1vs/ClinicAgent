namespace ClinicAgent.Domain.Enums;

public enum ConversationStatus
{
    // A IA responde.
    Assistant,

    // Passada para a clínica: a IA não responde até a clínica devolver.
    Human
}
