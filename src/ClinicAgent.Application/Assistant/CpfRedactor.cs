using System.Text.RegularExpressions;

namespace ClinicAgent.Application.Assistant;

// O CPF não pode ir para o modelo nem ficar no histórico (regras, seção 12).
// Troca qualquer sequência com formato de CPF (com ou sem pontuação) por um marcador.
public static partial class CpfRedactor
{
    public const string Placeholder = "[CPF removido]";

    [GeneratedRegex(@"(?<!\d)\d{3}[.\s]?\d{3}[.\s]?\d{3}[-\s]?\d{2}(?!\d)")]
    private static partial Regex CpfPattern();

    public static string Redact(string text) => CpfPattern().Replace(text, Placeholder);
}
