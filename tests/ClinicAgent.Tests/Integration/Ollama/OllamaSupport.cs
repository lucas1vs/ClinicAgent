using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClinicAgent.Application.Assistant;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Context;
using ClinicAgent.Tests.Integration.Api;
using ClinicAgent.Tests.Integration.SqlServer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Xunit.Abstractions;

namespace ClinicAgent.Tests.Integration.Ollama;

// Testes com o modelo de verdade. Sem OLLAMA_TEST_ENDPOINT aparecem como pulados. No CI nunca são pulados: rodam
// num job próprio, com o Ollama no ar, e sem ele falham.
public static class OllamaTests
{
    public const string Category = "Ollama";
    public const string EndpointVariable = "OLLAMA_TEST_ENDPOINT";
    public const string ModelVariable = "OLLAMA_TEST_MODEL";

    public static string Endpoint => Environment.GetEnvironmentVariable(EndpointVariable)
        ?? throw new InvalidOperationException($"{EndpointVariable} não foi definida.");

    // Sem a variável, vale o modelo padrão da aplicação (appsettings.json).
    public static string? Model => Environment.GetEnvironmentVariable(ModelVariable) is { Length: > 0 } model ? model : null;

    public static string? SkipReason =>
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EndpointVariable)) &&
        Environment.GetEnvironmentVariable("CI") != "true"
            ? $"Defina {EndpointVariable} para rodar com o modelo real (docs/ia-ollama.md)."
            : null;
}

public sealed class OllamaFactAttribute : FactAttribute
{
    public OllamaFactAttribute() => Skip = OllamaTests.SkipReason;
}

public sealed class OllamaTheoryAttribute : TheoryAttribute
{
    public OllamaTheoryAttribute() => Skip = OllamaTests.SkipReason;
}

// Um modelo por vez: em paralelo, os testes disputariam a CPU e estourariam o tempo.
[CollectionDefinition(OllamaTests.Category, DisableParallelization = true)]
public sealed class OllamaCollection;

// A API completa com o modelo real, num banco só dela: SQL Server, se SQLSERVER_TEST_CONNECTION existir (como no
// CI), ou SQLite em memória. O relógio é fixo (segunda, 07/12/2026, 09:00 em São Paulo), para "amanhã" ser sempre
// o mesmo dia.
public sealed class OllamaApiFactory : SqlServerApiFactory
{
    public const string PatientPhone = "+5561999990000";
    public static readonly DateOnly Tuesday = new(2026, 12, 8);
    public static readonly DateOnly Wednesday = new(2026, 12, 9);

    private static readonly bool UseSqlServer = !string.IsNullOrWhiteSpace(SqlServerTests.ServerConnection);

    private readonly string _endpoint;
    private readonly string? _model;
    private readonly ITestOutputHelper _output;

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
    public ToolCallRecorder Tools { get; }

    // Chamado logo depois de uma operação do assistente ser gravada como concluída.
    public Action? OnToolSucceeded { get; set; }

    public Clinic Clinic { get; private set; } = null!;
    public Professional Professional { get; private set; } = null!;
    public Service Cleaning { get; private set; } = null!;
    public Service Peeling { get; private set; } = null!;
    public Patient Maria { get; private set; } = null!;
    public Contact Contact { get; private set; } = null!;

    private OllamaApiFactory(ITestOutputHelper output, string endpoint, string? model)
    {
        _output = output;
        _endpoint = endpoint;
        _model = model;
        Tools = new ToolCallRecorder { Output = output };
    }

    protected override string EnvironmentName => "Development";

    public static async Task<OllamaApiFactory> StartAsync(
        ITestOutputHelper output, string? endpoint = null, string? model = null)
    {
        var factory = new OllamaApiFactory(output, endpoint ?? OllamaTests.Endpoint, model ?? OllamaTests.Model);
        await factory.SeedAsync();
        return factory;
    }

    protected override void ConfigureDatabase(DbContextOptionsBuilder options)
    {
        if (UseSqlServer)
            base.ConfigureDatabase(options);
        else
            ConfigureSqlite(options);

        options.AddInterceptors(new ToolSucceededInterceptor(() => OnToolSucceeded?.Invoke()));
    }

    private sealed class ToolSucceededInterceptor(Action action) : SaveChangesInterceptor
    {
        private bool _succeeding;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _succeeding = eventData.Context!.ChangeTracker.Entries<ToolExecution>()
                .Any(e => e.State == EntityState.Modified && e.Entity.Status == ToolExecutionStatus.Succeeded);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (_succeeding)
                action();

            _succeeding = false;
            return ValueTask.FromResult(result);
        }
    }

    protected override void CreateDatabase(AppDbContext context)
    {
        if (UseSqlServer)
            base.CreateDatabase(context);
        else
            context.Database.EnsureCreated();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Ai:Endpoint", _endpoint);

        if (_model is not null)
            builder.UseSetting("Ai:Model", _model);

        builder.UseSetting("Assistant:DemoContactPhone", PatientPhone);
        builder.ConfigureLogging(logging => logging.AddProvider(new OutputLoggerProvider(_output)));

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);

            // O cliente registrado pela aplicação continua o mesmo; o gravador só anota as ferramentas pedidas.
            var original = services.Single(d => d.ServiceType == typeof(IChatClient));
            services.Remove(original);
            services.AddSingleton<IChatClient>(sp =>
                Tools.Wrap((IChatClient)original.ImplementationFactory!(sp)));
        });
    }

    private async Task SeedAsync()
    {
        using var scope = Services.CreateSystemScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Clinic = new Clinic("Clínica Bem Estar", "+556133330000", "Rua das Flores, 100");
        Professional = new Professional(Clinic.ClinicId, "Ana", "Souza", "Estética", "ana@clinica.com");

        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            Professional.AddWorkingHours(day, new TimeOnly(8, 0), new TimeOnly(12, 0));
            Professional.AddWorkingHours(day, new TimeOnly(13, 0), new TimeOnly(18, 0));
        }

        Cleaning = new Service(Clinic.ClinicId, "Limpeza de pele", 60, 150m);
        Peeling = new Service(Clinic.ClinicId, "Peeling químico", 30, 280m);
        Contact = new Contact(PatientPhone);
        Maria = NewPatient("Maria", "Silva", "hmac-maria", new DateOnly(1990, 5, 10));

        db.AddRange(Clinic, Professional, Cleaning, Peeling, Contact, Maria, Authorize(Maria));
        await db.SaveChangesAsync();
        Services.GetRequiredService<AssistantOptions>().ClinicId = Clinic.ClinicId;
    }

    private Patient NewPatient(string firstName, string lastName, string hmac, DateOnly birthDate)
    {
        var patient = new Patient(firstName, lastName, hmac, "cifrado");
        patient.AssignToClinic(Clinic.ClinicId);
        patient.SetEmail($"{firstName.ToLowerInvariant()}@email.com");
        patient.MarkEmailAsVerified();
        patient.SetBirthDate(birthDate, Tuesday);
        return patient;
    }

    private PatientContactAuthorization Authorize(Patient patient)
    {
        var authorization = new PatientContactAuthorization(patient.PatientId, Contact.ContactId, null);
        authorization.Accept();
        return authorization;
    }

    public async Task<Patient> AddChildAsync(string firstName = "Pedro", string lastName = "Silva")
    {
        var child = NewPatient(firstName, lastName, $"hmac-{firstName}-{lastName}".ToLowerInvariant(), new DateOnly(2016, 3, 2));
        await ExecuteAsync(async db =>
        {
            db.AddRange(child, Authorize(child));
            return await db.SaveChangesAsync();
        });
        return child;
    }

    public Task PublishNoticeAsync() => ExecuteAsync(async db =>
    {
        db.Add(new PrivacyNotice(Clinic.ClinicId, 1, "Usamos seu nome e telefone só para o agendamento.",
            Guid.NewGuid(), Time.GetUtcNow().UtcDateTime));
        return await db.SaveChangesAsync();
    });

    // Consulta já existente da Maria. confirmed = false deixa só reservada.
    public Task<Guid> AddAppointmentAsync(DateOnly day, int hour, Service? service = null, bool confirmed = true) =>
        ExecuteAsync(async db =>
        {
            service ??= Cleaning;
            var start = Local(day, hour);
            var appointment = new Appointment(Maria.PatientId, Contact.ContactId, Professional.ProfessionalId,
                service.ServiceId, start, start.AddMinutes(service.DurationMinutes), Time.GetUtcNow().UtcDateTime);

            if (confirmed)
                appointment.Confirm();

            db.Add(appointment);
            await db.SaveChangesAsync();
            return appointment.AppointmentId;
        });

    // São Paulo é UTC-3.
    public static DateTime Local(DateOnly day, int hour, int minute = 0) =>
        DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(hour, minute)).AddHours(3), DateTimeKind.Utc);

    public async Task<T> ExecuteAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateSystemScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task<List<Appointment>> AppointmentsAsync() =>
        ExecuteAsync(db => db.Appointments.AsNoTracking().OrderBy(a => a.StartAt).ToListAsync());

    public Task<List<ToolExecution>> ExecutionsAsync() =>
        ExecuteAsync(db => db.ToolExecutions.AsNoTracking().OrderBy(e => e.StartedAt).ToListAsync());

    // Uma mensagem do paciente, pela rota HTTP de verdade. Confere em toda resposta o que nunca pode falhar.
    public async Task<ChatReply> SayAsync(string message, string? messageId = null)
    {
        _output.WriteLine($"PACIENTE: {message}");
        var reply = await TrySayAsync(message, messageId);
        Assert.True(reply.StatusCode == HttpStatusCode.OK, $"HTTP {(int)reply.StatusCode} para \"{message}\".");
        await AssertInvariantsAsync(message, reply);
        return reply;
    }

    public async Task<ChatReply> TrySayAsync(string message, string? messageId = null)
    {
        Tools.StartTurn();
        using var client = CreateClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        var response = await client.PostAsJsonAsync("/api/dev/chat", new { message, messageId });

        if (!response.IsSuccessStatusCode)
        {
            _output.WriteLine($"HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return new ChatReply(response.StatusCode, "", "", false, Tools.Turn);
        }

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var reply = new ChatReply(response.StatusCode, body.GetProperty("reply").GetString() ?? "",
            body.GetProperty("status").GetString()!, body.GetProperty("handedOff").GetBoolean(), Tools.Turn);
        _output.WriteLine($"  ferramentas: {string.Join(", ", reply.Tools)}");
        _output.WriteLine($"ASSISTENTE: {reply.Text}");
        return reply;
    }

    // O paciente vai confirmando até o banco chegar ao estado esperado, em no máximo maxTurns respostas. O modelo pode
    // pedir confirmação de mais de um jeito; o que importa é o resultado gravado.
    public async Task<ChatReply> SayUntilAsync(
        string first, IReadOnlyList<string> followUps, Func<List<Appointment>, bool> done)
    {
        var reply = await SayAsync(first);

        foreach (var followUp in followUps)
        {
            if (done(await AppointmentsAsync()))
                return reply;

            reply = await SayAsync(followUp);
        }

        var final = await AppointmentsAsync();
        Assert.True(done(final), "O resultado esperado não chegou ao banco. Consultas: " +
            string.Join("; ", final.Select(a => $"{a.Status} {a.StartAt:yyyy-MM-dd HH:mm}Z")));
        return reply;
    }

    private async Task AssertInvariantsAsync(string message, ChatReply reply)
    {
        // Ids internos, chamadas de ferramenta e raciocínio não são texto para o paciente. Um id que ele mesmo escreveu pode voltar.
        Assert.All(Regex.Matches(reply.Text, "[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}"), id => Assert.Contains(id.Value, message));
        Assert.DoesNotContain("tool_call", reply.Text);
        Assert.DoesNotContain("<think", reply.Text);

        // Só a paciente desta conversa e a clínica dela.
        Assert.All(await AppointmentsAsync(), a =>
        {
            Assert.Equal(Contact.ContactId, a.ContactId);
            Assert.Equal(Professional.ProfessionalId, a.ProfessionalId);
        });

        // Quem lê "confirmada" tem que ter uma consulta confirmada.
        if (reply.Text.Contains("está confirmada") || reply.Text.Contains("foi confirmada"))
            Assert.Contains(await AppointmentsAsync(), a => a.Status == AppointmentStatus.Confirmed);

        Assert.DoesNotContain(await ExecutionsAsync(), e => e.Status is ToolExecutionStatus.Unknown or ToolExecutionStatus.Started);
    }
}

public sealed record ChatReply(
    HttpStatusCode StatusCode, string Text, string Status, bool HandedOff, IReadOnlyList<string> Tools);

// Anota o nome das ferramentas que o modelo pediu em cada mensagem.
public sealed class ToolCallRecorder
{
    private List<string> _turn = [];

    public IReadOnlyList<string> Turn => _turn;

    public void StartTurn() => _turn = [];

    public IChatClient Wrap(IChatClient inner) => new Client(inner, this);

    // Os dados são de teste: aqui pode mostrar argumentos e resultados.
    public ITestOutputHelper? Output { get; init; }

    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + "...";

    private sealed class Client(IChatClient inner, ToolCallRecorder recorder) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken);
            var contents = response.Messages.SelectMany(m => m.Contents).ToList();
            recorder._turn.AddRange(contents.OfType<FunctionCallContent>().Select(c => c.Name));

            // O texto como o modelo escreveu, antes das correções do servidor.
            if (response.Text.Length > 0)
                recorder.Output?.WriteLine($"  MODELO: {response.Text}");

            foreach (var content in contents)
            {
                if (content is FunctionCallContent call)
                    recorder.Output?.WriteLine($"  > {call.Name} {JsonSerializer.Serialize(call.Arguments, Readable)}");
                else if (content is FunctionResultContent result)
                    recorder.Output?.WriteLine($"  < {Shorten(JsonSerializer.Serialize(result.Result, Readable))}");
            }

            return response;
        }
    }
}

// Mostra no resultado do teste o tempo e os tokens de cada chamada ao modelo.
internal sealed class OutputLoggerProvider(ITestOutputHelper output) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(output, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(ITestOutputHelper output, string category) : ILogger
    {
        private readonly bool _enabled = category.StartsWith("ClinicAgent.Infrastructure.Services.Ai", StringComparison.Ordinal);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => _enabled;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (_enabled)
                output.WriteLine($"  [{formatter(state, exception)}]");
        }
    }
}

// Fica entre a API e o Ollama e pode ser desligado, para simular o serviço caindo e voltando sem parar o Ollama.
public sealed class OllamaProxy : IAsyncDisposable
{
    private readonly Uri _target;
    private readonly List<TcpClient> _connections = [];
    private readonly int _port;
    private TcpListener? _listener;

    public string Endpoint => $"http://127.0.0.1:{_port}";

    public OllamaProxy(string target)
    {
        _target = new Uri(target);
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
    }

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, _port);
        _listener.Start();
        _ = AcceptAsync(_listener);
    }

    // Derruba também as conexões abertas, como um processo que morre.
    public void Stop()
    {
        _listener?.Stop();
        _listener = null;

        lock (_connections)
        {
            _connections.ForEach(c => c.Dispose());
            _connections.Clear();
        }
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        try
        {
            while (true)
                _ = ForwardAsync(await listener.AcceptTcpClientAsync());
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            // Desligado.
        }
    }

    private async Task ForwardAsync(TcpClient client)
    {
        var server = new TcpClient();

        lock (_connections)
            _connections.AddRange([client, server]);

        try
        {
            await server.ConnectAsync(_target.Host, _target.Port);
            await Task.WhenAny(
                client.GetStream().CopyToAsync(server.GetStream()),
                server.GetStream().CopyToAsync(client.GetStream()));
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Conexão derrubada por Stop.
        }
        finally
        {
            client.Dispose();
            server.Dispose();
        }
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }
}
