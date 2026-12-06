using ClinicAgent.Domain.Entities;

namespace ClinicAgent.Application.Abstractions.Persistence;

public interface IGoogleCalendarConnectionRepository
{
    Task<GoogleCalendarConnection?> GetByProfessionalIdAsync(Guid professionalId);

    Task AddAsync(GoogleCalendarConnection connection);

    void Remove(GoogleCalendarConnection connection);

    Task SaveChangesAsync();
}
