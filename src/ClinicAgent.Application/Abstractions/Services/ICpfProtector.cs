namespace ClinicAgent.Application.Abstractions.Services;

// O CPF nunca é gravado em texto: o HMAC serve para busca e unicidade,
// e a versão criptografada permite recuperar o número quando a clínica precisar.
public interface ICpfProtector
{
    string ComputeHmac(string normalizedCpf);

    string Encrypt(string normalizedCpf);

    string Decrypt(string encryptedCpf);
}
