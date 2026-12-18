using System.Security.Cryptography;
using System.Text;
using ClinicAgent.Application.Abstractions.Services;

namespace ClinicAgent.Infrastructure.Services.Security;

// HMAC-SHA256 com uma chave derivada (HKDF) da chave HMAC do CPF, com rótulo próprio: não precisa de
// mais um segredo na configuração e não reaproveita a mesma chave para outro fim.
public sealed class MessageFingerprint : IMessageFingerprint
{
    private static readonly byte[] Label = Encoding.UTF8.GetBytes("clinicagent:conversation-message-fingerprint");

    private readonly byte[] _key;

    public MessageFingerprint(string baseKeyBase64)
    {
        byte[] baseKey;

        try
        {
            baseKey = Convert.FromBase64String(baseKeyBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("A chave deve estar em Base64.", nameof(baseKeyBase64));
        }

        if (baseKey.Length < 32)
            throw new ArgumentException("A chave deve ter pelo menos 32 bytes.", nameof(baseKeyBase64));

        _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, baseKey, 32, info: Label);
    }

    public string Compute(string text) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text)));
}
