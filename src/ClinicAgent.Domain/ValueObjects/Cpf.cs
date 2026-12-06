namespace ClinicAgent.Domain.ValueObjects;

public static class Cpf
{
    // Remove pontuação e valida os dígitos verificadores. Retorna os 11 dígitos.
    public static string Normalize(string cpf)
    {
        if (string.IsNullOrWhiteSpace(cpf))
            throw new ArgumentException("O CPF é obrigatório.");

        var digits = new string(cpf.Where(char.IsAsciiDigit).ToArray());

        if (!IsValid(digits))
            throw new ArgumentException("CPF inválido.");

        return digits;
    }

    public static bool IsValid(string digits)
    {
        if (digits.Length != 11 || digits.Distinct().Count() == 1)
            return false;

        return CheckDigit(digits, 9) == digits[9] - '0' &&
               CheckDigit(digits, 10) == digits[10] - '0';
    }

    private static int CheckDigit(string digits, int length)
    {
        var sum = 0;

        for (var i = 0; i < length; i++)
            sum += (digits[i] - '0') * (length + 1 - i);

        var rest = sum * 10 % 11;

        return rest == 10 ? 0 : rest;
    }
}
