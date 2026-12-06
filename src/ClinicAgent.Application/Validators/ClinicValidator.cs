using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.Validators;

public class ClinicValidator : AbstractValidator<Clinic>
{
    public ClinicValidator()
    {
        RuleFor(c => c.Name)
            .NotEmpty()
            .WithMessage("O nome da clínica é obrigatório.")
            .MaximumLength(150)
            .WithMessage("O nome da clínica deve ter no máximo 150 caracteres.");

        RuleFor(c => c.PhoneNumber)
            .NotEmpty()
            .WithMessage("O telefone da clínica é obrigatório.")
            .MaximumLength(20)
            .WithMessage("O telefone da clínica deve ter no máximo 20 caracteres.");

        RuleFor(c => c.Address)
            .NotEmpty()
            .WithMessage("O endereço da clínica é obrigatório.")
            .MaximumLength(300)
            .WithMessage("O endereço deve ter no máximo 300 caracteres.");

        RuleFor(c => c.PixKey)
            .MaximumLength(150)
            .WithMessage("A chave Pix deve ter no máximo 150 caracteres.");

        RuleFor(c => c.Information)
            .MaximumLength(8000)
            .WithMessage("As informações da clínica devem ter no máximo 8000 caracteres.");

        RuleFor(c => c.TimeZoneId)
            .Must(BeAValidTimeZone)
            .WithMessage("O fuso horário informado é inválido.");
    }

    private static bool BeAValidTimeZone(string timeZoneId) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out _);
}
