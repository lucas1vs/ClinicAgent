using ClinicAgent.Application.Abstractions.Persistence;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Persistence.Context;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Repositories;

public class GoogleCalendarConnectionRepository : IGoogleCalendarConnectionRepository
{
    private readonly AppDbContext _context;

    public GoogleCalendarConnectionRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<GoogleCalendarConnection?> GetByProfessionalIdAsync(Guid professionalId) =>
        await _context.GoogleCalendarConnections.FirstOrDefaultAsync(c => c.ProfessionalId == professionalId);

    public async Task AddAsync(GoogleCalendarConnection connection) =>
        await _context.GoogleCalendarConnections.AddAsync(connection);

    public void Remove(GoogleCalendarConnection connection) =>
        _context.GoogleCalendarConnections.Remove(connection);

    public async Task SaveChangesAsync() =>
        await _context.SaveChangesAsync();
}
