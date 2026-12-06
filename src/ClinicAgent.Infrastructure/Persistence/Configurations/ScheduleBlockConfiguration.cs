using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class ScheduleBlockConfiguration : IEntityTypeConfiguration<ScheduleBlock>
{
    public void Configure(EntityTypeBuilder<ScheduleBlock> builder)
    {
        builder.HasKey(b => b.ScheduleBlockId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(b => b.ScheduleBlockId)
            .ValueGeneratedNever();

        // O banco não guarda o DateTimeKind; ao ler, as datas voltam marcadas como UTC.
        builder.Property(b => b.StartAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(b => b.EndAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(b => b.Reason)
            .IsRequired()
            .HasMaxLength(300);

        builder.Property(b => b.CreatedAt)
            .IsRequired();

        builder.HasOne(b => b.Professional)
            .WithMany(p => p.ScheduleBlocks)
            .HasForeignKey(b => b.ProfessionalId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(b => new { b.ProfessionalId, b.StartAt });
    }
}
