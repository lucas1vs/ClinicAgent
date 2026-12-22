using ClinicAgent.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class PrivacyNoticeConfiguration : IEntityTypeConfiguration<PrivacyNotice>
{
    public void Configure(EntityTypeBuilder<PrivacyNotice> builder)
    {
        builder.HasKey(n => n.PrivacyNoticeId);

        builder.Property(n => n.PrivacyNoticeId)
            .ValueGeneratedNever();

        builder.Property(n => n.Content)
            .IsRequired()
            .HasMaxLength(PrivacyNotice.MaxContentLength);

        builder.Property(n => n.ContentHash)
            .IsRequired()
            .HasMaxLength(PrivacyNotice.HashLength)
            .IsFixedLength();

        builder.Property(n => n.PublishedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(n => n.SupersededAt)
            .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.Ignore(n => n.IsCurrent);
        builder.Ignore(n => n.HasIntactContent);

        // Versão publicada é imutável: tentar gravar outra coisa nestas colunas lança erro.
        builder.IsImmutableExcept(nameof(PrivacyNotice.SupersededAt));

        builder.HasIndex(n => new { n.ClinicId, n.Version })
            .IsUnique();

        // Uma única versão vigente por clínica.
        builder.HasIndex(n => n.ClinicId)
            .IsUnique()
            .HasFilter("[SupersededAt] IS NULL");

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(n => n.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class PrivacyConsentRequestConfiguration : IEntityTypeConfiguration<PrivacyConsentRequest>
{
    public void Configure(EntityTypeBuilder<PrivacyConsentRequest> builder)
    {
        builder.HasKey(r => r.PrivacyConsentRequestId);

        builder.Property(r => r.PrivacyConsentRequestId)
            .ValueGeneratedNever();

        builder.Property(r => r.PresentedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        // Um pedido por paciente e versão do aviso.
        builder.HasIndex(r => new { r.PatientId, r.PrivacyNoticeId })
            .IsUnique();

        builder.HasOne<Clinic>().WithMany().HasForeignKey(r => r.ClinicId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Patient>().WithMany().HasForeignKey(r => r.PatientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Patient>().WithMany().HasForeignKey(r => r.DeclarantPatientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Notice).WithMany().HasForeignKey(r => r.PrivacyNoticeId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PrivacyAcceptanceConfiguration : IEntityTypeConfiguration<PrivacyAcceptance>
{
    public void Configure(EntityTypeBuilder<PrivacyAcceptance> builder)
    {
        builder.HasKey(a => a.PrivacyAcceptanceId);

        builder.Property(a => a.PrivacyAcceptanceId)
            .ValueGeneratedNever();

        builder.Property(a => a.AcceptedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.ConfigureManifestation();

        // Um aceite por paciente e versão: registrar de novo não duplica.
        builder.HasIndex(a => new { a.PatientId, a.PrivacyNoticeId })
            .IsUnique();
    }
}

public class PrivacyRefusalConfiguration : IEntityTypeConfiguration<PrivacyRefusal>
{
    public void Configure(EntityTypeBuilder<PrivacyRefusal> builder)
    {
        builder.HasKey(r => r.PrivacyRefusalId);

        builder.Property(r => r.PrivacyRefusalId)
            .ValueGeneratedNever();

        builder.Property(r => r.RefusedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.ConfigureManifestation();

        // A mesma versão pode ser recusada mais de uma vez, mas cada mensagem gera uma recusa só.
        builder.HasIndex(r => new { r.PatientId, r.EvidenceMessageId })
            .IsUnique();
    }
}

public class PatientGuardianshipConfiguration : IEntityTypeConfiguration<PatientGuardianship>
{
    public void Configure(EntityTypeBuilder<PatientGuardianship> builder)
    {
        builder.HasKey(g => g.PatientGuardianshipId);

        builder.Property(g => g.PatientGuardianshipId)
            .ValueGeneratedNever();

        builder.Property(g => g.CreatedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        // Um responsável legal por dependente.
        builder.HasIndex(g => g.DependentPatientId)
            .IsUnique();

        builder.HasIndex(g => g.GuardianPatientId);

        builder.HasOne(g => g.Dependent).WithMany().HasForeignKey(g => g.DependentPatientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(g => g.Guardian).WithMany().HasForeignKey(g => g.GuardianPatientId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class PrivacyConfigurationExtensions
{
    // Colunas comuns a aceites e recusas. Só inclusão: um evento gravado nunca é alterado.
    public static void ConfigureManifestation<T>(this EntityTypeBuilder<T> builder) where T : PrivacyManifestationEvent
    {
        builder.Ignore(e => e.OccurredAt);

        builder.Property(e => e.NoticeContentHash)
            .IsRequired()
            .HasMaxLength(PrivacyNotice.HashLength)
            .IsFixedLength();

        builder.Property(e => e.RecordedAt)
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(e => e.EvidenceExternalMessageId)
            .HasMaxLength(ConversationMessage.MaxExternalIdLength);

        builder.Property(e => e.EvidenceText)
            .IsRequired()
            .HasMaxLength(PrivacyManifestationEvent.MaxEvidenceTextLength);

        builder.Property(e => e.EvidenceFingerprint)
            .HasMaxLength(ConversationMessage.FingerprintLength)
            .IsFixedLength();

        builder.IsImmutableExcept();

        builder.HasIndex(e => e.EvidenceMessageId);

        builder.HasOne<Clinic>().WithMany().HasForeignKey(e => e.ClinicId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Contact>().WithMany().HasForeignKey(e => e.DeclarantContactId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.Patient).WithMany().HasForeignKey(e => e.PatientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.Declarant).WithMany().HasForeignKey(e => e.DeclarantPatientId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.Notice).WithMany().HasForeignKey(e => e.PrivacyNoticeId).OnDelete(DeleteBehavior.Restrict);
    }

    // Chame depois de configurar as propriedades.
    public static void IsImmutableExcept<T>(this EntityTypeBuilder<T> builder, params string[] mutable) where T : class
    {
        foreach (var property in builder.Metadata.GetProperties())
        {
            if (!property.IsPrimaryKey() && !mutable.Contains(property.Name))
                property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        }
    }
}
