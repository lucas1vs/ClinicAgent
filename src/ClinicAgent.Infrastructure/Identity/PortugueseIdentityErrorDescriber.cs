using Microsoft.AspNetCore.Identity;

namespace ClinicAgent.Infrastructure.Identity;

public sealed class PortugueseIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError InvalidEmail(string? email) =>
        Error(nameof(InvalidEmail), "O e-mail é inválido.");

    public override IdentityError DuplicateEmail(string email) =>
        Error(nameof(DuplicateEmail), "Já existe um usuário com este e-mail. Use a associação de usuário existente.");

    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), DuplicateEmail(userName).Description);

    public override IdentityError PasswordMismatch() =>
        Error(nameof(PasswordMismatch), "A senha atual está incorreta.");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), $"A senha deve ter pelo menos {length} caracteres.");

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), "A senha deve ter pelo menos um número.");

    public override IdentityError PasswordRequiresLower() =>
        Error(nameof(PasswordRequiresLower), "A senha deve ter pelo menos uma letra minúscula.");

    public override IdentityError PasswordRequiresUpper() =>
        Error(nameof(PasswordRequiresUpper), "A senha deve ter pelo menos uma letra maiúscula.");

    private static IdentityError Error(string code, string description) =>
        new() { Code = code, Description = description };
}
