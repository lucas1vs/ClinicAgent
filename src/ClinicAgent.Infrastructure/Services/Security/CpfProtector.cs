using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Security;

// HMAC-SHA256 para busca e unicidade do CPF, AES-GCM para guardar o número de forma reversível.
public class CpfProtector : ICpfProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _hmacKey;
    private readonly byte[] _encryptionKey;

    public CpfProtector(string hmacKeyBase64, string encryptionKeyBase64)
    {
        _hmacKey = DecodeKey(hmacKeyBase64, nameof(hmacKeyBase64));
        _encryptionKey = DecodeKey(encryptionKeyBase64, nameof(encryptionKeyBase64));

        if (_hmacKey.Length < 32)
            throw new ArgumentException("A chave HMAC do CPF deve ter pelo menos 32 bytes.", nameof(hmacKeyBase64));

        if (_encryptionKey.Length != 32)
            throw new ArgumentException("A chave de criptografia do CPF deve ter 32 bytes.", nameof(encryptionKeyBase64));
    }

    public string ComputeHmac(string normalizedCpf)
    {
        EnsureCpf(normalizedCpf);

        var hash = HMACSHA256.HashData(_hmacKey, Encoding.UTF8.GetBytes(normalizedCpf));

        return Convert.ToHexStringLower(hash);
    }

    public string Encrypt(string normalizedCpf)
    {
        EnsureCpf(normalizedCpf);

        var plain = Encoding.UTF8.GetBytes(normalizedCpf);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plain.Length];

        using var aes = new AesGcm(_encryptionKey, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Decrypt(string encryptedCpf)
    {
        var data = Convert.FromBase64String(encryptedCpf);

        if (data.Length <= NonceSize + TagSize)
            throw new ArgumentException("CPF criptografado inválido.", nameof(encryptedCpf));

        var nonce = data.AsSpan(0, NonceSize);
        var tag = data.AsSpan(NonceSize, TagSize);
        var cipher = data.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(_encryptionKey, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);

        return Encoding.UTF8.GetString(plain);
    }

    private static void EnsureCpf(string cpf)
    {
        if (string.IsNullOrWhiteSpace(cpf) || cpf.Length != 11 || !cpf.All(char.IsAsciiDigit))
            throw new ArgumentException("O CPF deve estar normalizado com 11 dígitos.", nameof(cpf));
    }

    private static byte[] DecodeKey(string base64, string paramName)
    {
        if (string.IsNullOrWhiteSpace(base64))
            throw new ArgumentException("A chave é obrigatória.", paramName);

        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("A chave deve estar em Base64.", paramName);
        }
    }
}
