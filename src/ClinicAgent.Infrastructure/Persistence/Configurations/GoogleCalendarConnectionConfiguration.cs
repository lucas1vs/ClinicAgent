using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class GoogleCalendarConnectionConfiguration : IEntityTypeConfiguration<GoogleCalendarConnection>
{
    public void Configure(EntityTypeBuilder<GoogleCalendarConnection> builder)
    {
        builder.HasKey(c => c.GoogleCalendarConnectionId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(c => c.GoogleCalendarConnectionId)
            .ValueGeneratedNever();

        // Um profissional tem no máximo uma conta Google conectada.
        builder.HasIndex(c => c.ProfessionalId)
            .IsUnique();

        builder.Property(c => c.GoogleAccountEmail)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(c => c.RefreshTokenEncrypted)
            .IsRequired()
            .HasMaxLength(2048);

        builder.Property(c => c.ConnectedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.HasOne(c => c.Professional)
            .WithMany()
            .HasForeignKey(c => c.ProfessionalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
