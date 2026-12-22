using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;

namespace ClinicAgent.Application.UseCases.Clinics;

// Um administrador cadastra outra clínica e vira administrador dela. Não dá acesso a nenhuma clínica
// existente; para trabalhar na nova, é preciso fazer login nela.
public class RegisterClinicUseCase
{
    private readonly CreateClinicUseCase _createClinic;
    private readonly IUserAccountService _accounts;
    private readonly IClinicMembershipRepository _memberships;
    private readonly ICurrentUser _currentUser;
    private readonly TimeProvider _timeProvider;

    public RegisterClinicUseCase(
        CreateClinicUseCase createClinic,
        IUserAccountService accounts,
        IClinicMembershipRepository memberships,
        ICurrentUser currentUser,
        TimeProvider timeProvider)
    {
        _createClinic = createClinic;
        _accounts = accounts;
        _memberships = memberships;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
    }

    public async Task<Clinic> ExecuteAsync(ClinicData data)
    {
        var user = await _accounts.FindByIdAsync(_currentUser.UserId)
            ?? throw new KeyNotFoundException("Usuário não encontrado.");

        // Mesma regra da associação a outra clínica: quem definiu a senha inicial não pode herdar o acesso.
        if (user.HasTemporaryPassword)
            throw new InvalidOperationException("Troque a senha inicial antes de cadastrar outra clínica.");

        return await _memberships.InSerializableTransactionAsync(async () =>
        {
            var clinic = await _createClinic.ExecuteAsync(data);

            await _memberships.AddAsync(new ClinicMembership(
                user.UserId, clinic.ClinicId, ClinicRole.ClinicAdmin, _timeProvider.GetUtcNow().UtcDateTime));
            await _memberships.SaveChangesAsync();

            return clinic;
        });
    }
}
