using ClinicAgent.Application.Abstractions.Security;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClinicAgent.Infrastructure.Persistence.Context;

// IdentityUserContext: usuários do Identity sem as tabelas de papéis globais, porque aqui o papel
// depende da clínica (ClinicMembership).
public class AppDbContext : IdentityUserContext<ApplicationUser, Guid>
{
    private readonly IClinicScope _clinicScope;

    // O IClinicScope é obrigatório: se faltar na injeção, o contexto não é criado. Não existe um padrão
    // "enxerga tudo".
    public AppDbContext(DbContextOptions<AppDbContext> options, IClinicScope clinicScope)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(clinicScope);
        _clinicScope = clinicScope;
    }

    public DbSet<Patient> Patients { get; set; }
    public DbSet<PatientContactAuthorization> PatientContactAuthorizations { get; set; }
    public DbSet<Contact> Contacts { get; set; }
    public DbSet<Appointment> Appointments { get; set; }
    public DbSet<Professional> Professionals { get; set; }
    public DbSet<Clinic> Clinics { get; set; }
    public DbSet<Service> Services { get; set; }
    public DbSet<WorkingHours> WorkingHours { get; set; }
    public DbSet<ScheduleBlock> ScheduleBlocks { get; set; }
    public DbSet<EmailVerification> EmailVerifications { get; set; }
    public DbSet<GoogleCalendarConnection> GoogleCalendarConnections { get; set; }
    public DbSet<Conversation> Conversations { get; set; }
    public DbSet<ConversationMessage> ConversationMessages { get; set; }
    public DbSet<ToolExecution> ToolExecutions { get; set; }
    public DbSet<PrivacyNotice> PrivacyNotices { get; set; }
    public DbSet<PrivacyConsentRequest> PrivacyConsentRequests { get; set; }
    public DbSet<PrivacyAcceptance> PrivacyAcceptances { get; set; }
    public DbSet<PrivacyRefusal> PrivacyRefusals { get; set; }
    public DbSet<PatientGuardianship> PatientGuardianships { get; set; }
    public DbSet<ClinicMembership> ClinicMemberships { get; set; }
    public DbSet<UserSession> UserSessions { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }

    // Lidos a cada consulta (o EF os trata como parâmetros), não na criação do contexto.
    private bool SeesAllClinics => _clinicScope.SeesAllClinics;
    private Guid VisibleClinicId => _clinicScope.ClinicId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(AppDbContext).Assembly);

        ApplyClinicFilters(modelBuilder);
    }

    // Isolamento entre clínicas: toda consulta a estas entidades enxerga só a clínica ativa. Um id de
    // outra clínica se comporta como um id que não existe, venha da URL ou do corpo.
    //
    // Fora do filtro, de propósito:
    // - Contact: é só um telefone, compartilhado entre clínicas; nenhuma rota lê contato pelo id.
    // - Usuários, associações e sessões: usados antes de haver clínica ativa (login). Os repositórios
    //   deles recebem a clínica explicitamente.
    private void ApplyClinicFilters(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Clinic>().HasQueryFilter(c => SeesAllClinics || c.ClinicId == VisibleClinicId);
        modelBuilder.Entity<Professional>().HasQueryFilter(p => SeesAllClinics || p.ClinicId == VisibleClinicId);
        modelBuilder.Entity<Service>().HasQueryFilter(s => SeesAllClinics || s.ClinicId == VisibleClinicId);
        modelBuilder.Entity<Patient>().HasQueryFilter(p => SeesAllClinics || p.ClinicId == VisibleClinicId);
        modelBuilder.Entity<Conversation>().HasQueryFilter(c => SeesAllClinics || c.ClinicId == VisibleClinicId);

        modelBuilder.Entity<PrivacyNotice>().HasQueryFilter(n => SeesAllClinics || n.ClinicId == VisibleClinicId);
        modelBuilder.Entity<PrivacyConsentRequest>().HasQueryFilter(r => SeesAllClinics || r.ClinicId == VisibleClinicId);
        modelBuilder.Entity<PrivacyAcceptance>().HasQueryFilter(a => SeesAllClinics || a.ClinicId == VisibleClinicId);
        modelBuilder.Entity<PrivacyRefusal>().HasQueryFilter(r => SeesAllClinics || r.ClinicId == VisibleClinicId);
        modelBuilder.Entity<PatientGuardianship>()
            .HasQueryFilter(g => SeesAllClinics || g.Dependent.ClinicId == VisibleClinicId);

        modelBuilder.Entity<Appointment>()
            .HasQueryFilter(a => SeesAllClinics || a.Professional.ClinicId == VisibleClinicId);
        modelBuilder.Entity<WorkingHours>()
            .HasQueryFilter(w => SeesAllClinics || w.Professional.ClinicId == VisibleClinicId);
        modelBuilder.Entity<ScheduleBlock>()
            .HasQueryFilter(b => SeesAllClinics || b.Professional.ClinicId == VisibleClinicId);
        modelBuilder.Entity<GoogleCalendarConnection>()
            .HasQueryFilter(c => SeesAllClinics || c.Professional.ClinicId == VisibleClinicId);

        modelBuilder.Entity<EmailVerification>()
            .HasQueryFilter(v => SeesAllClinics || v.Patient.ClinicId == VisibleClinicId);
        modelBuilder.Entity<PatientContactAuthorization>()
            .HasQueryFilter(a => SeesAllClinics || a.Patient.ClinicId == VisibleClinicId);

        modelBuilder.Entity<ConversationMessage>()
            .HasQueryFilter(m => SeesAllClinics || m.Conversation.ClinicId == VisibleClinicId);
        modelBuilder.Entity<ToolExecution>()
            .HasQueryFilter(t => SeesAllClinics ||
                Conversations.Any(c => c.ConversationId == t.ConversationId && c.ClinicId == VisibleClinicId));
    }
}
