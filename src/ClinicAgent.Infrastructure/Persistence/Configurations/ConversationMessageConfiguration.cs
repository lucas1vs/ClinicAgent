using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.HasKey(m => m.MessageId);

        builder.Property(m => m.MessageId)
            .ValueGeneratedNever();

        builder.Property(m => m.Sequence)
            .IsRequired();

        builder.Property(m => m.Role)
            .IsRequired();

        builder.Property(m => m.Content)
            .IsRequired()
            .HasMaxLength(ConversationMessage.MaxContentLength);

        builder.Property(m => m.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(m => m.ExternalMessageId)
            .HasMaxLength(ConversationMessage.MaxExternalIdLength);

        builder.Property(m => m.ContentFingerprint)
            .HasMaxLength(ConversationMessage.FingerprintLength)
            .IsFixedLength();

        // Uma resposta por mensagem do paciente.
        builder.HasIndex(m => m.ReplyToMessageId)
            .IsUnique()
            .HasFilter("[ReplyToMessageId] IS NOT NULL");

        // Ordem das mensagens e leitura das últimas N. Único: duas gravações simultâneas na
        // mesma conversa não conseguem usar a mesma posição.
        builder.HasIndex(m => new { m.ConversationId, m.Sequence })
            .IsUnique();

        // A mesma mensagem do canal não é processada duas vezes.
        builder.HasIndex(m => new { m.ConversationId, m.ExternalMessageId })
            .IsUnique()
            .HasFilter("[ExternalMessageId] IS NOT NULL");
    }
}
