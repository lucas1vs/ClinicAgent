using System.Text.RegularExpressions;

namespace ClinicAgent.Application.Assistant;

// O paciente pode mandar dados pessoais por conta própria, mesmo sem ninguém pedir. Antes de gravar a
// mensagem ou mandar para o modelo, troca CPF, e-mail e telefone por marcadores (regras, seção 12).
// Não pega tudo (nome, endereço e dados de saúde em texto livre continuam passando): é uma redução, não
// uma garantia. Ver docs/assistente.md.
public static partial class PersonalDataRedactor
{
    public const string CpfPlaceholder = "[CPF removido]";
    public const string EmailPlaceholder = "[e-mail removido]";
    public const string PhonePlaceholder = "[telefone removido]";

    // 000.000.000-00, 00000000000, 000 000 000 00. Não pega pedaços de ids (letras ou hífen ao lado).
    [GeneratedRegex(@"(?<![\w-])\d{3}[.\s]?\d{3}[.\s]?\d{3}[-.\s]?\d{2}(?![\w-])")]
    private static partial Regex CpfPattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    // +55 61 99999-0000, (61) 99999-0000, 61999990000, 9999-0000 com DDD.
    [GeneratedRegex(@"(?<![\w-])(?:\+?55[\s-]?)?\(?\d{2}\)?[\s-]?9?\d{4}[\s-]?\d{4}(?![\w-])")]
    private static partial Regex PhonePattern();

    public static string Redact(string text)
    {
        // CPF antes do telefone: os dois podem ter 11 dígitos.
        text = CpfPattern().Replace(text, CpfPlaceholder);
        text = EmailPattern().Replace(text, EmailPlaceholder);
        return PhonePattern().Replace(text, PhonePlaceholder);
    }
}
