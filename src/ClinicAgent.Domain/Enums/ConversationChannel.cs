namespace ClinicAgent.Domain.Enums;

// Canal por onde a conversa chegou. Definido pelo servidor, nunca pelo modelo ou pelo paciente.
public enum ConversationChannel
{
    // Rota de demonstração (só em Development, com o contato fixo da configuração).
    DevelopmentChat = 1,
    WhatsApp = 2
}
