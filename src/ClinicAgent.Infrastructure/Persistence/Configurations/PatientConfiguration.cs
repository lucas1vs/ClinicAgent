
using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class PatientConfiguration : IEntityTypeConfiguration<Patient>
{
    public void Configure(EntityTypeBuilder<Patient> builder)
    {
        builder.HasKey(p => p.PatientId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(p => p.PatientId)
            .ValueGeneratedNever();

        builder.Property(p => p.FirstName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(p => p.LastName)
            .IsRequired()
            .HasMaxLength(100);

        builder.Property(p => p.CpfHmac)
            .IsRequired()
            .HasMaxLength(64);

        // CPF único por clínica: uma clínica não descobre que o CPF existe em outra.
        builder.HasIndex(p => new { p.ClinicId, p.CpfHmac })
            .IsUnique();

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(p => p.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(p => p.CpfEncrypted)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(p => p.Email)
            .HasMaxLength(256);

        builder.Property(p => p.EmailVerifiedAt);

        builder.Property(p => p.BirthDate);

        // Coluna do modelo antigo, mantida como estava e só para leitura (LegacyPrivacyAcceptedAt).
        // O banco não guarda o DateTimeKind; ao ler, a data volta marcada como UTC.
        builder.Property(p => p.LegacyPrivacyAcceptedAt)
            .HasColumnName("PrivacyAcceptedAt")
            .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.Ignore(p => p.IsEmailVerified);

        builder.Property(p => p.CreatedAt)
            .IsRequired();

        builder.Property(p => p.IsActive)
            .IsRequired();

        builder.HasMany(p => p.Appointments)
            .WithOne(a => a.Patient)
            .HasForeignKey(a => a.PatientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(p => p.ContactAuthorizations)
            .WithOne(a => a.Patient)
            .HasForeignKey(a => a.PatientId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
