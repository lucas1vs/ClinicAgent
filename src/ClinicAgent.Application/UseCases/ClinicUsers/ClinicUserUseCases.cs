using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.ClinicUsers;

// Cria um usuário da equipe já associado à clínica, com uma senha inicial temporária.
public class CreateClinicUserUseCase
{
    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly TimeProvider _timeProvider;

    public CreateClinicUserUseCase(
        IUserAccountService accounts, IClinicMembershipRepository memberships, TimeProvider timeProvider)
    {
        _accounts = accounts;
        _memberships = memberships;
        _timeProvider = timeProvider;
    }

    public async Task<ClinicUser> ExecuteAsync(
        Guid clinicId, string email, string fullName, string password, ClinicRole role)
    {
        ClinicMembership.EnsureValidRole(role);

        // Usuário e associação nascem juntos: uma falha no meio não deixa usuário solto.
        return await _memberships.InSerializableTransactionAsync(async () =>
        {
            var user = await _accounts.CreateAsync(email, fullName, password);
            var membership = new ClinicMembership(
                user.UserId, clinicId, role, _timeProvider.GetUtcNow().UtcDateTime);

            await _memberships.AddAsync(membership);
            await _memberships.SaveChangesAsync();

            return ClinicUserMapper.Map(user, membership);
        });
    }
}

// Associa à clínica alguém que já tem usuário (ex.: trabalha em duas clínicas) ou reativa um vínculo antigo.
public class AssociateClinicUserUseCase
{
    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly TimeProvider _timeProvider;

    public AssociateClinicUserUseCase(
        IUserAccountService accounts, IClinicMembershipRepository memberships, TimeProvider timeProvider)
    {
        _accounts = accounts;
        _memberships = memberships;
        _timeProvider = timeProvider;
    }

    public async Task<ClinicUser> ExecuteAsync(Guid clinicId, string email, ClinicRole role)
    {
        ClinicMembership.EnsureValidRole(role);

        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Informe o e-mail do usuário.");

        var user = await _accounts.FindByEmailAsync(email);

        if (user is null || !user.IsActive)
            throw new KeyNotFoundException("Usuário não encontrado.");

        var membership = await _memberships.GetAsync(user.UserId, clinicId);

        if (membership is { IsActive: true })
            throw new InvalidOperationException("Este usuário já está associado à clínica.");

        if (membership is null)
        {
            // Quem criou a conta em outra clínica ainda sabe a senha inicial. Sem esta regra, essa pessoa
            // entraria aqui usando a conta do funcionário.
            if (user.HasTemporaryPassword)
                throw new InvalidOperationException(
                    "O usuário precisa trocar a senha inicial antes de ser associado a outra clínica.");

            membership = new ClinicMembership(
                user.UserId, clinicId, role, _timeProvider.GetUtcNow().UtcDateTime);
            await _memberships.AddAsync(membership);
        }
        else
        {
            membership.Reactivate(role);
        }

        await _memberships.SaveChangesAsync();

        return ClinicUserMapper.Map(user, membership);
    }
}

public class ChangeClinicUserRoleUseCase
{
    private readonly IClinicMembershipRepository _memberships;

    public ChangeClinicUserRoleUseCase(IClinicMembershipRepository memberships)
    {
        _memberships = memberships;
    }

    public Task ExecuteAsync(Guid clinicId, Guid userId, ClinicRole role)
    {
        ClinicMembership.EnsureValidRole(role);

        return _memberships.InSerializableTransactionAsync(async () =>
        {
            var membership = await _memberships.GetAsync(userId, clinicId);

            if (membership is not { IsActive: true })
                throw new KeyNotFoundException("Usuário não encontrado.");

            if (role != ClinicRole.ClinicAdmin)
                await LastAdminRule.EnsureAnotherAdminAsync(_memberships, membership);

            membership.ChangeRole(role);
            await _memberships.SaveChangesAsync();
            return true;
        });
    }
}

// Tira o acesso do usuário a esta clínica. A conta e os vínculos com outras clínicas não mudam.
public class DeactivateClinicUserUseCase
{
    private readonly IClinicMembershipRepository _memberships;
    private readonly IUserSessionRepository _sessions;
    private readonly TimeProvider _timeProvider;

    public DeactivateClinicUserUseCase(
        IClinicMembershipRepository memberships, IUserSessionRepository sessions, TimeProvider timeProvider)
    {
        _memberships = memberships;
        _sessions = sessions;
        _timeProvider = timeProvider;
    }

    public Task ExecuteAsync(Guid clinicId, Guid userId) =>
        _memberships.InSerializableTransactionAsync(async () =>
        {
            var membership = await _memberships.GetAsync(userId, clinicId);

            if (membership is not { IsActive: true })
                throw new KeyNotFoundException("Usuário não encontrado.");

            await LastAdminRule.EnsureAnotherAdminAsync(_memberships, membership);

            membership.Deactivate();
            await _memberships.SaveChangesAsync();
            await _sessions.RevokeAllAsync(userId, clinicId, _timeProvider.GetUtcNow().UtcDateTime);
            return true;
        });
}

internal static class LastAdminRule
{
    // Uma clínica nunca fica sem administrador ativo.
    public static async Task EnsureAnotherAdminAsync(
        IClinicMembershipRepository memberships, ClinicMembership membership)
    {
        if (membership.Role == ClinicRole.ClinicAdmin &&
            !await memberships.HasActiveAdminAsync(membership.ClinicId, exceptUserId: membership.UserId))
            throw new InvalidOperationException(
                "Este é o último administrador ativo da clínica. Defina outro antes de continuar.");
    }
}

internal static class ClinicUserMapper
{
    public static ClinicUser Map(UserAccount user, ClinicMembership membership) => new(
        user.UserId, user.Email, user.FullName, membership.Role, membership.IsActive, membership.CreatedAt);
}
