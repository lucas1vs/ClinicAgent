using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class ToolExecutionConfiguration : IEntityTypeConfiguration<ToolExecution>
{
    public void Configure(EntityTypeBuilder<ToolExecution> builder)
    {
        builder.HasKey(t => t.ToolExecutionId);

        builder.Property(t => t.ToolExecutionId)
            .ValueGeneratedNever();

        builder.Property(t => t.ToolName)
            .IsRequired()
            .HasMaxLength(ToolExecution.MaxToolNameLength);

        builder.Property(t => t.IdempotencyKey)
            .IsRequired()
            .HasMaxLength(ToolExecution.KeyLength)
            .IsFixedLength();

        builder.Property(t => t.Status)
            .IsRequired();

        builder.Property(t => t.ResultJson)
            .HasMaxLength(ToolExecution.MaxResultLength);

        builder.Property(t => t.Error)
            .HasMaxLength(ToolExecution.MaxErrorLength);

        builder.Property(t => t.StartedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(t => t.CompletedAt)
            .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.Ignore(t => t.IsFinished);

        // A mesma operação do mesmo turno nunca roda duas vezes.
        builder.HasIndex(t => t.IdempotencyKey)
            .IsUnique();

        // Operações de um turno, e as que ficaram em Started numa conversa.
        builder.HasIndex(t => t.PatientMessageId);
        builder.HasIndex(t => new { t.ConversationId, t.Status });

        // Só a conversa tem chave estrangeira (com exclusão em cascata). A mensagem é referenciada pelo id,
        // sem chave estrangeira, para não criar dois caminhos de cascata no SQL Server.
        builder.HasOne<Conversation>()
            .WithMany()
            .HasForeignKey(t => t.ConversationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
