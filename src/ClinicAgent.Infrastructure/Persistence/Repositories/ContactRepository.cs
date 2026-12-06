using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class ContactRepository : IContactRepository
{
    private readonly AppDbContext _context;

    public ContactRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Contact?> GetByIdAsync(Guid contactId) =>
        await _context.Contacts.FirstOrDefaultAsync(c => c.ContactId == contactId);

    public async Task<Contact?> GetByPhoneNumberAsync(string phoneNumber) =>
        await _context.Contacts.FirstOrDefaultAsync(c => c.PhoneNumber == phoneNumber);

    public async Task AddAsync(Contact contact) =>
        await _context.Contacts.AddAsync(contact);
}
