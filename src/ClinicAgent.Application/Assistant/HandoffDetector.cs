using System.Globalization;
using System.Text;

namespace ClinicAgent.Application.Assistant;

// Regra no código, sem depender do prompt: mensagens que pedem uma pessoa, relatam algo que pode ser
// grave, reclamam ou pedem a exclusão dos dados vão direto para a clínica, sem passar pelo modelo.
// É uma lista simples de expressões: pega os casos óbvios; o resto continua coberto pelo prompt.
public static class HandoffDetector
{
    public sealed record Detection(string Reason, bool Urgent);

    private static readonly (string Reason, bool Urgent, string[] Terms)[] Rules =
    [
        ("Possível urgência relatada pelo paciente", true,
        [
            "sangramento", "sangrando", "falta de ar", "dificuldade para respirar", "desmaiei", "desmaio",
            "reacao alergica", "alergia forte", "inchaco no rosto", "dor muito forte", "dor intensa",
            "dor insuportavel", "emergencia", "infeccao", "infeccionou", "febre alta", "pus"
        ]),
        ("Paciente pediu atendimento humano", false,
        [
            "atendente", "falar com uma pessoa", "falar com alguem", "falar com um humano",
            "atendimento humano", "falar com a recepcao", "falar com a secretaria"
        ]),
        ("Reclamação", false, ["reclamacao", "reclamar", "procon", "insatisfeit*"]),
        ("Pedido de exclusão de dados", false,
        [
            "apagar meus dados", "excluir meus dados", "apaguem meus dados", "remover meus dados", "lgpd"
        ])
    ];

    public static Detection? Detect(string message)
    {
        var normalized = Normalize(message);

        foreach (var (reason, urgent, terms) in Rules)
        {
            if (terms.Any(term => ContainsTerm(normalized, term)))
                return new Detection(reason, urgent);
        }

        return null;
    }

    // Procura o termo como palavra inteira (evita "pus" em "pusemos"). Termo terminado em * vale como prefixo.
    private static bool ContainsTerm(string text, string term)
    {
        var prefix = term.EndsWith('*');
        term = term.TrimEnd('*');
        var index = text.IndexOf(term, StringComparison.Ordinal);

        while (index >= 0)
        {
            var startsWord = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var end = index + term.Length;
            var endsWord = prefix || end >= text.Length || !char.IsLetterOrDigit(text[end]);

            if (startsWord && endsWord)
                return true;

            index = text.IndexOf(term, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        }

        return builder.ToString();
    }
}
