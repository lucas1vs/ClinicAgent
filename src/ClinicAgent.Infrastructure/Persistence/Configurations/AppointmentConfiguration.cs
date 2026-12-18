
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.HasKey(a => a.AppointmentId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(a => a.AppointmentId)
            .ValueGeneratedNever();

        // O banco não guarda o DateTimeKind; ao ler, as datas voltam marcadas como UTC.
        builder.Property(a => a.StartAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(a => a.EndAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(a => a.Status)
            .IsRequired();

        builder.Property(a => a.CreatedAt)
            .IsRequired();

        builder.Property(a => a.HoldExpiresAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(a => a.CancelledBy);

        builder.Property(a => a.CancelledAt);

        builder.Property(a => a.ReminderSentAt);

        builder.Property(a => a.ReminderAnsweredAt);

        builder.Property(a => a.ReminderUnanswered)
            .IsRequired();

        builder.Ignore(a => a.IsActive);

        builder.Property(a => a.GoogleCalendarId)
            .HasMaxLength(256);

        builder.Property(a => a.GoogleEventId)
            .HasMaxLength(512);

        // Relacionamento com Patient
        builder.HasOne(a => a.Patient)
            .WithMany(p => p.Appointments)
            .HasForeignKey(a => a.PatientId)
            .OnDelete(DeleteBehavior.Restrict);

        // Relacionamento com Contact
        builder.HasOne(a => a.Contact)
            .WithMany(c => c.Appointments)
            .HasForeignKey(a => a.ContactId)
            .OnDelete(DeleteBehavior.Restrict);

        // Relacionamento com Professional
        builder.HasOne(a => a.Professional)
            .WithMany(p => p.Appointments)
            .HasForeignKey(a => a.ProfessionalId)
            .OnDelete(DeleteBehavior.Restrict);

        // O relacionamento com Service está em ServiceConfiguration.

        // Índice para a busca de reservas vencidas
        builder.HasIndex(a => new { a.Status, a.HoldExpiresAt });

        // Auto relacionamento de reagendamento
        builder.HasOne(a => a.RescheduledFromAppointment)
            .WithOne(a => a.RescheduledToAppointment)
            .HasForeignKey<Appointment>(a => a.RescheduledFromAppointmentId)
            .OnDelete(DeleteBehavior.Restrict);

        // A mesma operação (chave de idempotência) não cria duas consultas.
        builder.Property(a => a.IdempotencyKey)
            .HasMaxLength(Appointment.IdempotencyKeyLength);

        builder.HasIndex(a => a.IdempotencyKey)
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");

        // Índice para evitar consultas com o mesmo horário inicial
        // para o mesmo profissional, considerando Pending e Confirmed.
        builder.HasIndex(a => new { a.ProfessionalId, a.StartAt })
            .IsUnique()
            .HasFilter($"[Status] IN ({(int)AppointmentStatus.Pending}, {(int)AppointmentStatus.Confirmed})");
    }
}
