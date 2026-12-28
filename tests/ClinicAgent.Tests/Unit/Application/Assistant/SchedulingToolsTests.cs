using ClinicAgent.Application.Assistant;
using ClinicAgent.Application.UseCases.Appointments;
using ClinicAgent.Domain.Entities;
using ClinicAgent.Domain.Enums;
using ClinicAgent.Infrastructure.Persistence.Repositories;
using ClinicAgent.Tests.Unit.Application.Scheduling;
using Microsoft.EntityFrameworkCore;
using static ClinicAgent.Tests.Unit.Application.Scheduling.SchedulingTestContext;

namespace ClinicAgent.Tests.Unit.Application.Assistant;

// "Agora" no contexto é segunda 07/12/2026, 09:00 em São Paulo. Os horários que o LLM
// manda e recebe são locais da clínica; no banco ficam em UTC (São Paulo = UTC-3).
public class SchedulingToolsTests
{
    private static SchedulingTools CreateTools(SchedulingTestContext ctx, Guid? clinicId = null, Guid? contactId = null)
    {
        var factory = new SchedulingToolsFactory(
            new ClinicRepository(ctx.Context),
            new ServiceRepository(ctx.Context),
            new ProfessionalRepository(ctx.Context),
            new PatientContactAuthorizationRepository(ctx.Context),
            new AppointmentRepository(ctx.Context),
            new GetAvailableSlotsUseCase(
                new ProfessionalRepository(ctx.Context), new ServiceRepository(ctx.Context), ctx.Availability),
            ctx.Book,
            ctx.Confirm,
            ctx.Reschedule,
            ctx.Cancel,
            ctx.Time);

        return factory.Create(new AssistantSession(clinicId ?? ctx.Clinic.ClinicId, contactId ?? ctx.Contact.ContactId));
    }

    private static DateTime LocalTime(DateOnly date, int hour) => date.ToDateTime(new TimeOnly(hour, 0));

    [Fact]
    public async Task ListarServicos_ShouldReturnActiveServicesOfClinic()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).ListarServicosAsync();

        Assert.True(result.Success);
        var service = Assert.Single(result.Data!);
        Assert.Equal("Limpeza de pele", service.Name);
        Assert.Equal(60, service.DurationMinutes);
    }

    [Fact]
    public async Task ListarProfissionais_ShouldReturnProfessionalsOfClinic()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).ListarProfissionaisAsync();

        var professional = Assert.Single(result.Data!);
        Assert.Equal("Ana Souza", professional.Name);
    }

    [Fact]
    public async Task ListarPacientes_ShouldReturnPatientsAuthorizedForContact()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).ListarPacientesAsync();

        var patient = Assert.Single(result.Data!);
        Assert.Equal(ctx.Patient.PatientId, patient.PatientId);
    }

    [Fact]
    public async Task ListarHorariosLivres_ShouldReturnLocalTimes()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).ListarHorariosLivresAsync(
            ctx.Professional.ProfessionalId, ctx.Service.ServiceId, Tuesday);

        Assert.True(result.Success);
        Assert.Equal("2026-12-08T08:00", result.Data![0].Start);
        Assert.Equal("2026-12-08T09:00", result.Data[0].End);
        Assert.DoesNotContain(result.Data, s => s.Start == "2026-12-08T12:00");
    }

    [Fact]
    public async Task ListarHorariosLivres_WithTooManyDays_ShouldFailWithMessage()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).ListarHorariosLivresAsync(
            ctx.Professional.ProfessionalId, ctx.Service.ServiceId, Tuesday, dias: 30);

        Assert.False(result.Success);
        Assert.Contains("7 dias", result.Error);
    }

    [Fact]
    public async Task MarcarConsulta_ShouldConvertLocalTimeToUtcAndCreatePendingAppointment()
    {
        await using var ctx = await CreateAsync();

        var result = await CreateTools(ctx).MarcarConsultaAsync(
            ctx.Patient.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId, LocalTime(Tuesday, 9));

        Assert.True(result.Success);
        Assert.Equal("Pending", result.Data!.Status);
        Assert.Equal("2026-12-08T09:00", result.Data.Start);

        var saved = await ctx.Context.Set<Appointment>().SingleAsync();
        Assert.Equal(Local(Tuesday, 9), saved.StartAt);
        Assert.Equal(ctx.Contact.ContactId, saved.ContactId);
    }

    [Fact]
    public async Task MarcarConsulta_BreakingBusinessRule_ShouldReturnUseCaseMessage()
    {
        await using var ctx = await CreateAsync();

        // Menos de 5 horas de antecedência.
        var result = await CreateTools(ctx).MarcarConsultaAsync(
            ctx.Patient.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId, LocalTime(Monday, 13));

        Assert.False(result.Success);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Empty(await ctx.Context.Set<Appointment>().ToListAsync());
    }

    [Fact]
    public async Task MarcarConsulta_WithProfessionalOfAnotherClinic_ShouldFail()
    {
        await using var ctx = await CreateAsync();

        // A sessão é de outra clínica: o id do profissional mandado pelo LLM não pode ser aceito.
        var result = await CreateTools(ctx, clinicId: Guid.NewGuid()).MarcarConsultaAsync(
            ctx.Patient.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId, LocalTime(Tuesday, 9));

        Assert.False(result.Success);
        Assert.Empty(await ctx.Context.Set<Appointment>().ToListAsync());
    }

    [Fact]
    public async Task MarcarConsulta_ForPatientNotAuthorizedForContact_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        var stranger = new Contact("+5511888888888");
        ctx.Context.Add(stranger);
        await ctx.Context.SaveChangesAsync();

        var result = await CreateTools(ctx, contactId: stranger.ContactId).MarcarConsultaAsync(
            ctx.Patient.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId, LocalTime(Tuesday, 9));

        Assert.False(result.Success);
        Assert.Contains("autorizado", result.Error);
    }

    [Fact]
    public async Task ConfirmarConsulta_ShouldConfirmAndCreateCalendarEvent()
    {
        await using var ctx = await CreateAsync();
        var tools = CreateTools(ctx);
        var booked = await tools.MarcarConsultaAsync(
            ctx.Patient.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId, LocalTime(Tuesday, 9));

        var result = await tools.ConfirmarConsultaAsync(booked.Data!.AppointmentId);

        Assert.True(result.Success);
        Assert.Equal("Confirmed", result.Data!.Status);
        Assert.Single(ctx.Calendar.Events);
    }

    [Fact]
    public async Task RemarcarConsulta_ShouldMoveToNewLocalTime()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var result = await CreateTools(ctx).RemarcarConsultaAsync(appointment.AppointmentId, LocalTime(Tuesday, 14));

        Assert.True(result.Success);
        Assert.Equal("2026-12-08T14:00", result.Data!.Start);

        ctx.Context.ChangeTracker.Clear();
        var old = await ctx.Context.Set<Appointment>().SingleAsync(a => a.AppointmentId == appointment.AppointmentId);
        Assert.NotEqual(AppointmentStatus.Confirmed, old.Status);
    }

    [Fact]
    public async Task CancelarConsulta_ShouldCancelAndRemoveCalendarEvent()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var result = await CreateTools(ctx).CancelarConsultaAsync(appointment.AppointmentId);

        Assert.True(result.Success);
        Assert.Empty(ctx.Calendar.Events);

        ctx.Context.ChangeTracker.Clear();
        var saved = await ctx.Context.Set<Appointment>().SingleAsync();
        Assert.Equal(AppointmentStatus.Cancelled, saved.Status);
    }

    [Fact]
    public async Task CancelarConsulta_FromAnotherContact_ShouldFail()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));
        var stranger = new Contact("+5511888888888");
        ctx.Context.Add(stranger);
        await ctx.Context.SaveChangesAsync();

        var result = await CreateTools(ctx, contactId: stranger.ContactId).CancelarConsultaAsync(appointment.AppointmentId);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task ListarMinhasConsultas_ShouldReturnActiveUpcomingAppointmentsWithNames()
    {
        await using var ctx = await CreateAsync();
        var confirmed = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));
        var pending = await ctx.BookAsync(Local(Tuesday, 14));
        var cancelled = await ctx.BookAndConfirmAsync(Local(Tuesday, 16));
        await ctx.Cancel.ExecuteAsync(cancelled.AppointmentId, ctx.Contact.ContactId);

        var result = await CreateTools(ctx).ListarMinhasConsultasAsync();

        Assert.True(result.Success);
        Assert.Equal(
            [confirmed.AppointmentId, pending.AppointmentId],
            result.Data!.Select(a => a.AppointmentId).ToList());

        var first = result.Data[0];
        Assert.Equal("Confirmed", first.Status);
        Assert.Equal("2026-12-08T09:00", first.Start);
        Assert.Equal((ctx.Patient.PatientId, "Maria"), (first.PatientId, first.PatientName));
        Assert.Equal("Limpeza de pele", first.ServiceName);
        Assert.Equal("Ana Souza", first.ProfessionalName);
    }

    [Fact]
    public async Task ListarMinhasConsultas_ShouldSkipExpiredHolds()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAsync(Local(Tuesday, 9));

        // A reserva vale 30 minutos.
        ctx.Time.Advance(TimeSpan.FromMinutes(31));

        var result = await CreateTools(ctx).ListarMinhasConsultasAsync();

        Assert.True(result.Success);
        Assert.Empty(result.Data!);
    }

    [Fact]
    public async Task ListarMinhasConsultas_ShouldNotShowAppointmentsOfPatientsFromOtherContacts()
    {
        await using var ctx = await CreateAsync();
        await ctx.BookAndConfirmAsync(Local(Tuesday, 9));
        var stranger = new Contact("+5511888888888");
        ctx.Context.Add(stranger);
        await ctx.Context.SaveChangesAsync();

        var result = await CreateTools(ctx, contactId: stranger.ContactId).ListarMinhasConsultasAsync();

        Assert.True(result.Success);
        Assert.Empty(result.Data!);
    }

    [Fact]
    public async Task ListarMinhasConsultas_ShouldOnlyReturnAppointmentsOfSessionClinic()
    {
        await using var ctx = await CreateAsync();
        var sameClinic = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        // Mesmo paciente com uma consulta em outra clínica, gravada direto no banco.
        var otherClinic = new Clinic("Outra Clínica", "+5511111111111", "Rua B, 200");
        var otherProfessional = new Professional(otherClinic.ClinicId, "Bia", "Lima", "Fisioterapia", "bia@outra.com");
        var otherService = new Service(otherClinic.ClinicId, "Fisioterapia", 60, 120m);
        var otherAppointment = new Appointment(
            ctx.Patient.PatientId, ctx.Contact.ContactId, otherProfessional.ProfessionalId, otherService.ServiceId,
            Local(Tuesday, 10), Local(Tuesday, 11), ctx.Time.GetUtcNow().UtcDateTime);
        otherAppointment.Confirm();
        ctx.Context.AddRange(otherClinic, otherProfessional, otherService, otherAppointment);
        await ctx.Context.SaveChangesAsync();

        var fromSessionClinic = await CreateTools(ctx).ListarMinhasConsultasAsync();
        var fromOtherClinic = await CreateTools(ctx, clinicId: otherClinic.ClinicId).ListarMinhasConsultasAsync();

        Assert.True(fromSessionClinic.Success);
        Assert.Equal(sameClinic.AppointmentId, Assert.Single(fromSessionClinic.Data!).AppointmentId);
        Assert.True(fromOtherClinic.Success);
        Assert.Equal(otherAppointment.AppointmentId, Assert.Single(fromOtherClinic.Data!).AppointmentId);
    }

    // O agente não passa pelo filtro de clínica do banco: a proteção tem que estar no código dele.
    [Fact]
    public async Task PatientOfAnotherClinic_ShouldNotBeListedNorBooked()
    {
        await using var ctx = await CreateAsync();
        var otherClinic = new Clinic("Outra Clínica", "+5511111111111", "Rua B, 200");
        var otherRecord = new Patient("Maria", "Silva", "hmac", "encrypted");
        otherRecord.AssignToClinic(otherClinic.ClinicId);
        otherRecord.SetEmail("maria@email.com");
        otherRecord.MarkEmailAsVerified();
        var authorization = new PatientContactAuthorization(otherRecord.PatientId, ctx.Contact.ContactId, null);
        authorization.Accept();
        ctx.Context.AddRange(otherClinic, otherRecord, authorization);
        await ctx.Context.SaveChangesAsync();
        var tools = CreateTools(ctx);

        var patients = await tools.ListarPacientesAsync();
        var booking = await tools.MarcarConsultaAsync(
            otherRecord.PatientId, ctx.Professional.ProfessionalId, ctx.Service.ServiceId,
            Tuesday.ToDateTime(new TimeOnly(9, 0)));

        Assert.Equal(ctx.Patient.PatientId, Assert.Single(patients.Data!).PatientId);
        Assert.False(booking.Success);
        Assert.Equal(0, await ctx.Context.Appointments.CountAsync());
    }

    [Fact]
    public async Task CancelarConsulta_FromSessionOfAnotherClinic_ShouldFailAndKeepAppointment()
    {
        await using var ctx = await CreateAsync();
        var appointment = await ctx.BookAndConfirmAsync(Local(Tuesday, 9));

        var result = await CreateTools(ctx, clinicId: Guid.NewGuid()).CancelarConsultaAsync(appointment.AppointmentId);

        Assert.False(result.Success);
        Assert.Equal("Consulta não encontrada.", result.Error);

        ctx.Context.ChangeTracker.Clear();
        var saved = await ctx.Context.Set<Appointment>().SingleAsync();
        Assert.Equal(AppointmentStatus.Confirmed, saved.Status);
    }
}
