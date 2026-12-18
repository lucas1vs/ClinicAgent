using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.HasKey(c => c.ConversationId);

        builder.Property(c => c.ConversationId)
            .ValueGeneratedNever();

        builder.Property(c => c.Status)
            .IsRequired();

        builder.Property(c => c.HandoffReason)
            .HasMaxLength(Conversation.MaxHandoffReasonLength);

        builder.Property(c => c.HandedOffAt)
            .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.Property(c => c.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(c => c.LastMessageAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Ignore(c => c.IsWithHuman);

        // Uma conversa por contato em cada clínica.
        builder.HasIndex(c => new { c.ClinicId, c.ContactId })
            .IsUnique();

        // Lista de conversas esperando a clínica.
        builder.HasIndex(c => new { c.ClinicId, c.Status });

        builder.HasOne(c => c.Clinic)
            .WithMany()
            .HasForeignKey(c => c.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.Contact)
            .WithMany()
            .HasForeignKey(c => c.ContactId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Messages)
            .WithOne(m => m.Conversation)
            .HasForeignKey(m => m.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
