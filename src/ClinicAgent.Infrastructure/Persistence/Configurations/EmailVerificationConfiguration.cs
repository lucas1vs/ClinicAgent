using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class EmailVerificationConfiguration : IEntityTypeConfiguration<EmailVerification>
{
    public void Configure(EntityTypeBuilder<EmailVerification> builder)
    {
        builder.HasKey(v => v.EmailVerificationId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(v => v.EmailVerificationId)
            .ValueGeneratedNever();

        builder.Property(v => v.Email)
            .IsRequired()
            .HasMaxLength(256);

        // Só o hash HMAC do código é gravado, nunca o código em si.
        builder.Property(v => v.CodeHash)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(v => v.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(v => v.ExpiresAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(v => v.LastCodeSentAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(v => v.VerifiedAt)
            .HasConversion(
                v => v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.Property(v => v.ResendCount).IsRequired();

        builder.Property(v => v.FailedAttempts).IsRequired();

        builder.Ignore(v => v.IsVerified);

        builder.HasIndex(v => v.PatientId);

        builder.HasOne(v => v.Patient)
            .WithMany()
            .HasForeignKey(v => v.PatientId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
