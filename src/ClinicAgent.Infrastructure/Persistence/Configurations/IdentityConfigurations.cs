using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClinicAgent.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(u => u.FullName)
            .IsRequired()
            .HasMaxLength(ApplicationUser.MaxFullNameLength);

        // O Identity só confere e-mail repetido na aplicação; o índice garante também no banco.
        builder.HasIndex(u => u.NormalizedEmail)
            .HasDatabaseName("EmailIndex")
            .IsUnique();
    }
}

// Limita as chaves compostas do Identity ao tamanho máximo de índice do SQL Server (900 bytes).
public class IdentityKeysConfiguration :
    IEntityTypeConfiguration<IdentityUserLogin<Guid>>, IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    private const int MaxKeyLength = 128;

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder)
    {
        builder.Property(l => l.LoginProvider).HasMaxLength(MaxKeyLength);
        builder.Property(l => l.ProviderKey).HasMaxLength(MaxKeyLength);
    }

    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder)
    {
        builder.Property(t => t.LoginProvider).HasMaxLength(MaxKeyLength);
        builder.Property(t => t.Name).HasMaxLength(MaxKeyLength);
    }
}

public class ClinicMembershipConfiguration : IEntityTypeConfiguration<ClinicMembership>
{
    public void Configure(EntityTypeBuilder<ClinicMembership> builder)
    {
        builder.HasKey(m => m.ClinicMembershipId);

        builder.Property(m => m.ClinicMembershipId)
            .ValueGeneratedNever();

        builder.Property(m => m.Role)
            .IsRequired();

        builder.Property(m => m.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        // Um vínculo por usuário em cada clínica.
        builder.HasIndex(m => new { m.UserId, m.ClinicId })
            .IsUnique();

        // Lista de usuários e busca por administrador ativo.
        builder.HasIndex(m => new { m.ClinicId, m.Role, m.IsActive });

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(m => m.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.HasKey(s => s.UserSessionId);

        builder.Property(s => s.UserSessionId)
            .ValueGeneratedNever();

        builder.Property(s => s.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(s => s.ExpiresAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        builder.Property(s => s.RevokedAt)
            .HasConversion(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        builder.HasIndex(s => new { s.UserId, s.ClinicId });
        builder.HasIndex(s => s.ExpiresAt);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Clinic>()
            .WithMany()
            .HasForeignKey(s => s.ClinicId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(s => s.RefreshTokens)
            .WithOne(t => t.Session)
            .HasForeignKey(t => t.UserSessionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.HasKey(t => t.RefreshTokenId);

        builder.Property(t => t.RefreshTokenId)
            .ValueGeneratedNever();

        builder.Property(t => t.TokenHash)
            .IsRequired()
            .HasMaxLength(RefreshToken.HashLength)
            .IsFixedLength();

        builder.HasIndex(t => t.TokenHash)
            .IsUnique();

        builder.Property(t => t.CreatedAt)
            .IsRequired()
            .HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        // Duas trocas simultâneas do mesmo token: só uma grava.
        builder.Property(t => t.UsedAt)
            .IsConcurrencyToken();
    }
}
