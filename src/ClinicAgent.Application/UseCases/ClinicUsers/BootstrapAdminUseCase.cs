using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Application.UseCases.Clinics;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.ClinicUsers;

// Seção "Bootstrap" da configuração. Vazia por padrão: sem AdminEmail nada acontece.
public sealed class BootstrapOptions
{
    public const string SectionName = "Bootstrap";

    public string? AdminEmail { get; set; }
    public string? AdminName { get; set; }
    public string? AdminPassword { get; set; }

    // Clínica já cadastrada: pelo id ou pelo telefone.
    public Guid? ClinicId { get; set; }
    public string? ClinicPhoneNumber { get; set; }

    // Clínica nova (quando o telefone não está cadastrado).
    public string? ClinicName { get; set; }
    public string? ClinicAddress { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(AdminEmail);
}

public sealed record BootstrapResult(Guid ClinicId, bool AdminCreated);

// Cria o primeiro administrador de uma clínica ao subir a API. Só age se a clínica não tiver nenhum
// administrador ativo, então deixar a configuração no lugar não recria nem altera contas.
public class BootstrapAdminUseCase
{
    private readonly IClinicRepository _clinics;
    private readonly CreateClinicUseCase _createClinic;
    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly TimeProvider _timeProvider;

    public BootstrapAdminUseCase(
        IClinicRepository clinics,
        CreateClinicUseCase createClinic,
        IUserAccountService accounts,
        IClinicMembershipRepository memberships,
        TimeProvider timeProvider)
    {
        _clinics = clinics;
        _createClinic = createClinic;
        _accounts = accounts;
        _memberships = memberships;
        _timeProvider = timeProvider;
    }

    public Task<BootstrapResult> ExecuteAsync(BootstrapOptions options) =>
        _memberships.InSerializableTransactionAsync(async () =>
        {
            if (!options.IsConfigured)
                throw new InvalidOperationException("Bootstrap:AdminEmail não foi configurado.");

            var clinicId = await ResolveClinicAsync(options);

            if (await _memberships.HasActiveAdminAsync(clinicId))
                return new BootstrapResult(clinicId, AdminCreated: false);

            // Conta existente é só associada; a senha dela não muda.
            var user = await _accounts.FindByEmailAsync(options.AdminEmail!);

            if (user is null)
            {
                if (string.IsNullOrEmpty(options.AdminPassword))
                    throw new InvalidOperationException("Bootstrap:AdminPassword não foi configurado.");

                user = await _accounts.CreateAsync(
                    options.AdminEmail!, options.AdminName ?? "Administrador", options.AdminPassword);
            }
            else if (!user.IsActive)
            {
                throw new InvalidOperationException("O usuário de Bootstrap:AdminEmail está desativado.");
            }

            var membership = await _memberships.GetAsync(user.UserId, clinicId);

            if (membership is null)
                await _memberships.AddAsync(new ClinicMembership(
                    user.UserId, clinicId, ClinicRole.ClinicAdmin, _timeProvider.GetUtcNow().UtcDateTime));
            else
                membership.Reactivate(ClinicRole.ClinicAdmin);

            await _memberships.SaveChangesAsync();

            return new BootstrapResult(clinicId, AdminCreated: true);
        });

    private async Task<Guid> ResolveClinicAsync(BootstrapOptions options)
    {
        if (options.ClinicId is { } id && id != Guid.Empty)
        {
            var clinic = await _clinics.GetByIdAsync(id)
                ?? throw new InvalidOperationException("A clínica de Bootstrap:ClinicId não existe.");

            return clinic.ClinicId;
        }

        if (string.IsNullOrWhiteSpace(options.ClinicPhoneNumber))
            throw new InvalidOperationException("Informe Bootstrap:ClinicId ou Bootstrap:ClinicPhoneNumber.");

        var existing = await _clinics.GetByPhoneNumberAsync(options.ClinicPhoneNumber.Trim());

        if (existing is not null)
            return existing.ClinicId;

        var created = await _createClinic.ExecuteAsync(new ClinicData(
            options.ClinicName ?? string.Empty,
            options.ClinicPhoneNumber,
            options.ClinicAddress ?? string.Empty,
            TimeZoneId: null, PixKey: null, Information: null));

        return created.ClinicId;
    }
}
