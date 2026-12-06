using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Security;

// AES-256-GCM para segredos guardados no banco (ex.: acesso ao Google Agenda de cada clínica).
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public AesGcmSecretProtector(string keyBase64)
    {
        if (string.IsNullOrWhiteSpace(keyBase64))
            throw new ArgumentException("A chave é obrigatória.", nameof(keyBase64));

        try
        {
            _key = Convert.FromBase64String(keyBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("A chave deve estar em Base64.", nameof(keyBase64));
        }

        if (_key.Length != 32)
            throw new ArgumentException("A chave de criptografia deve ter 32 bytes.", nameof(keyBase64));
    }

    public string Protect(string plainText)
    {
        ArgumentException.ThrowIfNullOrEmpty(plainText);

        var plain = Encoding.UTF8.GetBytes(plainText);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plain.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag);

        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    public string Unprotect(string protectedText)
    {
        var data = Convert.FromBase64String(protectedText);

        if (data.Length <= NonceSize + TagSize)
            throw new ArgumentException("Valor criptografado inválido.", nameof(protectedText));

        var plain = new byte[data.Length - NonceSize - TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), plain);

        return Encoding.UTF8.GetString(plain);
    }
}
