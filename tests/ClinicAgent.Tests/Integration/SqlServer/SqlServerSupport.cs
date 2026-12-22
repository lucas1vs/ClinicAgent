using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Tests.Integration.Api;
using ClinicAgent.Tests.Unit.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ClinicAgent.Tests.Integration.SqlServer;

// Cenários que o SQLite não reproduz: bloqueios, deadlock e o SQL das migrations.
// Sem SQLSERVER_TEST_CONNECTION aparecem como pulados. No CI nunca são pulados: sem o servidor, falham.
public static class SqlServerTests
{
    public const string Variable = "SQLSERVER_TEST_CONNECTION";

    public static string? ServerConnection => Environment.GetEnvironmentVariable(Variable);

    public static string? SkipReason =>
        string.IsNullOrWhiteSpace(ServerConnection) && Environment.GetEnvironmentVariable("CI") != "true"
            ? $"Defina {Variable} para rodar contra um SQL Server real (veja o README)."
            : null;
}

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute() => Skip = SqlServerTests.SkipReason;
}

public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute() => Skip = SqlServerTests.SkipReason;
}

// Banco novo, com nome próprio, apagado no fim. Nunca usa um banco que já existe.
public sealed class SqlServerTestDatabase : IDisposable
{
    public string ConnectionString { get; }

    public SqlServerTestDatabase()
    {
        if (string.IsNullOrWhiteSpace(SqlServerTests.ServerConnection))
            throw new InvalidOperationException($"{SqlServerTests.Variable} não foi definida.");

        ConnectionString = new SqlConnectionStringBuilder(SqlServerTests.ServerConnection)
        {
            InitialCatalog = $"ClinicAgentTests_{Guid.NewGuid():N}"
        }.ConnectionString;
    }

    public AppDbContext CreateContext(TestClinicScope? scope = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options,
            scope ?? TestClinicScope.AllClinics);

    // target: nome da última migration a aplicar; sem ele, aplica todas.
    public async Task MigrateAsync(string? target = null)
    {
        await using var context = CreateContext();
        await context.GetService<IMigrator>().MigrateAsync(target);
    }

    public void Dispose()
    {
        using var context = CreateContext();
        context.Database.EnsureDeleted();
    }
}

// A API de verdade sobre um SQL Server de verdade, com o banco criado pelas migrations.
public class SqlServerApiFactory : ApiFactory
{
    private readonly Lazy<SqlServerTestDatabase> _database = new(() => new SqlServerTestDatabase());

    public SqlServerTestDatabase Database => _database.Value;

    public SaveBarrier Barrier { get; } = new();

    protected override void ConfigureDatabase(DbContextOptionsBuilder options) =>
        options.UseSqlServer(Database.ConnectionString).AddInterceptors(Barrier);

    protected override void CreateDatabase(AppDbContext context) => context.Database.Migrate();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && _database.IsValueCreated)
            _database.Value.Dispose();
    }
}

// Garante a sobreposição em vez de contar com a sorte: segura cada requisição no momento de gravar, depois
// de já ter lido e validado, até todas chegarem ao mesmo ponto.
public sealed class SaveBarrier : SaveChangesInterceptor
{
    private sealed record Meeting(Type Entity, int Participants, TaskCompletionSource AllArrived)
    {
        public int Arrived;
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private volatile Meeting? _meeting;

    // Vale para as próximas gravações que alteram TEntity.
    public void Arm<TEntity>(int participants) =>
        _meeting = new Meeting(typeof(TEntity), participants,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_meeting is { } meeting && eventData.Context!.ChangeTracker.Entries()
                .Any(e => e.State == EntityState.Modified && e.Metadata.ClrType == meeting.Entity))
        {
            if (Interlocked.Increment(ref meeting.Arrived) == meeting.Participants)
            {
                _meeting = null;
                meeting.AllArrived.SetResult();
            }

            // Se alguém não chegar, o teste falha aqui: sem sobreposição ele não provaria nada.
            await meeting.AllArrived.Task.WaitAsync(Timeout, cancellationToken);
        }

        return result;
    }
}
