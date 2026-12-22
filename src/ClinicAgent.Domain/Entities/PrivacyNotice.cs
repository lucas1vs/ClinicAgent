using System.Security.Cryptography;
using System.Text;

namespace ClinicAgent.Domain.Entities;

// Uma versão publicada do aviso de privacidade de uma clínica. O conteúdo nunca muda depois de publicado:
// para alterar o texto, a clínica publica outra versão e esta vira histórico.
public class PrivacyNotice
{
    // Cabe, com a resposta do assistente, numa mensagem (ConversationMessage.MaxContentLength).
    public const int MaxContentLength = 2800;
    public const int HashLength = 64;

    public Guid PrivacyNoticeId { get; private set; }
    public Guid ClinicId { get; private set; }

    // 1, 2, 3... dentro da clínica.
    public int Version { get; private set; }

    public string Content { get; private set; } = null!;

    // SHA-256 do conteúdo, para detectar uma alteração feita direto no banco.
    public string ContentHash { get; private set; } = null!;

    public DateTime PublishedAt { get; private set; }
    public Guid PublishedByUserId { get; private set; }

    // Vazio na versão vigente. Só uma por clínica (índice único).
    public DateTime? SupersededAt { get; private set; }

    private PrivacyNotice()
    {
    }

    public PrivacyNotice(Guid clinicId, int version, string content, Guid publishedByUserId, DateTime nowUtc)
    {
        if (clinicId == Guid.Empty)
            throw new ArgumentException("A clínica é obrigatória.");

        if (version <= 0)
            throw new ArgumentException("A versão do aviso deve ser positiva.");

        if (publishedByUserId == Guid.Empty)
            throw new ArgumentException("Informe quem está publicando o aviso.");

        content = NormalizeContent(content);

        if (content.Length == 0)
            throw new ArgumentException("O texto do aviso é obrigatório.");

        if (content.Length > MaxContentLength)
            throw new ArgumentException($"O texto do aviso pode ter no máximo {MaxContentLength} caracteres.");

        PrivacyNoticeId = Guid.NewGuid();
        ClinicId = clinicId;
        Version = version;
        Content = content;
        ContentHash = ComputeHash(content);
        PublishedByUserId = publishedByUserId;
        PublishedAt = nowUtc;
    }

    public bool IsCurrent => SupersededAt is null;

    public bool HasIntactContent => ComputeHash(Content) == ContentHash;

    public void Supersede(DateTime nowUtc)
    {
        if (!IsCurrent)
            throw new InvalidOperationException("Esta versão do aviso já foi substituída.");

        SupersededAt = nowUtc;
    }

    public static string NormalizeContent(string? content) =>
        (content ?? string.Empty).Replace("\r\n", "\n").Trim();

    public static string ComputeHash(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
