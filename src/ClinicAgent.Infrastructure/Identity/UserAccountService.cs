using ClinicAgent.Application.Abstractions.Security;
using Microsoft.AspNetCore.Identity;

namespace ClinicAgent.Infrastructure.Identity;

public sealed class UserAccountService : IUserAccountService
{
    // Hash qualquer, só para gastar o mesmo tempo quando o usuário não existe: sem isso, a resposta mais
    // rápida revelaria quais e-mails têm conta.
    private static readonly string DummyHash =
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString());

    private readonly UserManager<ApplicationUser> _users;
    private readonly TimeProvider _timeProvider;

    public UserAccountService(UserManager<ApplicationUser> users, TimeProvider timeProvider)
    {
        _users = users;
        _timeProvider = timeProvider;
    }

    public async Task<UserAccount?> CheckCredentialsAsync(string email, string password)
    {
        var user = await _users.FindByEmailAsync(email.Trim());

        if (user is null || !user.IsActive || await _users.IsLockedOutAsync(user))
        {
            _users.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyHash, password);
            return null;
        }

        if (!await _users.CheckPasswordAsync(user, password))
        {
            await _users.AccessFailedAsync(user);
            return null;
        }

        if (user.AccessFailedCount > 0)
            await _users.ResetAccessFailedCountAsync(user);

        return Map(user);
    }

    public async Task<UserAccount?> FindByIdAsync(Guid userId) =>
        await _users.FindByIdAsync(userId.ToString()) is { } user ? Map(user) : null;

    public async Task<UserAccount?> FindByEmailAsync(string email) =>
        await _users.FindByEmailAsync(email.Trim()) is { } user ? Map(user) : null;

    public async Task<UserAccount> CreateAsync(string email, string fullName, string password)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Trim().Length > ApplicationUser.MaxEmailLength)
            throw new ArgumentException("O e-mail é inválido.");

        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length > ApplicationUser.MaxFullNameLength)
            throw new ArgumentException($"O nome é obrigatório, com até {ApplicationUser.MaxFullNameLength} caracteres.");

        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("A senha é obrigatória.");

        var normalized = email.Trim().ToLowerInvariant();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = normalized,
            Email = normalized,
            FullName = fullName.Trim(),
            HasTemporaryPassword = true,
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        ThrowIfFailed(await _users.CreateAsync(user, password));

        return Map(user);
    }

    public async Task ChangePasswordAsync(Guid userId, string currentPassword, string newPassword)
    {
        var user = await _users.FindByIdAsync(userId.ToString())
            ?? throw new KeyNotFoundException("Usuário não encontrado.");

        // Gravado junto com a senha nova, na mesma atualização do Identity.
        var wasTemporary = user.HasTemporaryPassword;
        user.HasTemporaryPassword = false;

        var result = await _users.ChangePasswordAsync(user, currentPassword, newPassword);

        if (!result.Succeeded)
            user.HasTemporaryPassword = wasTemporary;

        ThrowIfFailed(result);
    }

    private static UserAccount Map(ApplicationUser user) =>
        new(user.Id, user.Email!, user.FullName, user.IsActive, user.HasTemporaryPassword);

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (result.Succeeded)
            return;

        // O e-mail também é o nome de usuário, então o Identity repete o mesmo erro duas vezes.
        var message = string.Join(" ", result.Errors.Select(e => e.Description).Distinct());

        throw result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail)
                                            or nameof(IdentityErrorDescriber.DuplicateUserName)
                                            or nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? new InvalidOperationException(message)
            : new ArgumentException(message);
    }
}
