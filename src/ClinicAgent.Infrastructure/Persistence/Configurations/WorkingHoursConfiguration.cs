using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class WorkingHoursConfiguration : IEntityTypeConfiguration<WorkingHours>
{
    public void Configure(EntityTypeBuilder<WorkingHours> builder)
    {
        builder.ToTable("WorkingHours");

        builder.HasKey(w => w.WorkingHoursId);

        // O Id é gerado pela própria entidade (Guid.NewGuid), não pelo banco.
        builder.Property(w => w.WorkingHoursId)
            .ValueGeneratedNever();

        builder.Property(w => w.DayOfWeek)
            .IsRequired();

        builder.Property(w => w.StartTime)
            .IsRequired();

        builder.Property(w => w.EndTime)
            .IsRequired();

        builder.HasOne(w => w.Professional)
            .WithMany(p => p.WorkingHours)
            .HasForeignKey(w => w.ProfessionalId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(w => new { w.ProfessionalId, w.DayOfWeek });
    }
}
