namespace ClinicAgent.Application.Abstractions.Services;

// HMAC do texto original da mensagem do paciente. Serve para recusar o mesmo id de mensagem com outro
// conteúdo sem guardar o texto original (que pode ter CPF, e-mail ou telefone).
public interface IMessageFingerprint
{
    // 64 caracteres hexadecimais.
    string Compute(string text);
}
