using ClinicAgent.Domain.Entities;
using FluentValidation;

namespace ClinicAgent.Application.Validators;

public class ScheduleBlockValidator : AbstractValidator<ScheduleBlock>
{
    public ScheduleBlockValidator()
    {
        RuleFor(b => b.ProfessionalId)
            .NotEmpty()
            .WithMessage("O profissional é obrigatório.");

        RuleFor(b => b.EndAt)
            .GreaterThan(b => b.StartAt)
            .WithMessage("O fim do bloqueio deve ser posterior ao início.");

        RuleFor(b => b.Reason)
            .NotEmpty()
            .WithMessage("O motivo do bloqueio é obrigatório.")
            .MaximumLength(300)
            .WithMessage("O motivo deve ter no máximo 300 caracteres.");
    }
}
