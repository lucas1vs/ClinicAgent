using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IContactRepository
{
    Task<Contact?> GetByIdAsync(Guid contactId);

    Task<Contact?> GetByPhoneNumberAsync(string phoneNumber);

    Task AddAsync(Contact contact);
}
