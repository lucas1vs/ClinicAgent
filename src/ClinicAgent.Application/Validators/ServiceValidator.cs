using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.Validators;

public class ServiceValidator : AbstractValidator<Service>
{
    public ServiceValidator()
    {
        RuleFor(s => s.ClinicId)
            .NotEmpty()
            .WithMessage("A clínica é obrigatória.");

        RuleFor(s => s.Name)
            .NotEmpty()
            .WithMessage("O nome do serviço é obrigatório.")
            .MaximumLength(150)
            .WithMessage("O nome do serviço deve ter no máximo 150 caracteres.");

        RuleFor(s => s.Description)
            .MaximumLength(1000)
            .WithMessage("A descrição deve ter no máximo 1000 caracteres.");

        RuleFor(s => s.DurationMinutes)
            .InclusiveBetween(1, Service.MaxDurationMinutes)
            .WithMessage($"A duração do serviço deve estar entre 1 e {Service.MaxDurationMinutes} minutos.");

        RuleFor(s => s.Price)
            .GreaterThanOrEqualTo(0)
            .WithMessage("O preço do serviço não pode ser negativo.");
    }
}
