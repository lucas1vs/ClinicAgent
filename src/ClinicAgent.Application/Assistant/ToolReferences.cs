using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Application.Assistant;

// O modelo não vê nem escreve ids do banco: recebe referências curtas ("servico-1", "consulta-2") e o servidor
// troca de volta. Um GUID são mais de 20 tokens, que um modelo pequeno copia devagar e às vezes errado.
// Vale só para uma mensagem do paciente. Cada referência tem tipo: um serviço no lugar de um paciente é recusado.
// Não é autorização: os casos de uso continuam conferindo clínica e contato de cada id.
public sealed partial class ToolReferences
{
    private static readonly IReadOnlyDictionary<string, string> Prefixes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["serviceId"] = "servico",
            ["professionalId"] = "profissional",
            ["patientId"] = "paciente",
            ["appointmentId"] = "consulta"
        };

    private readonly Dictionary<string, Guid> _ids = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s*[\(\[]?\b(id:? )?`?(servico|profissional|paciente|consulta)-\d+\b`?[\)\]]?", RegexOptions.IgnoreCase)]
    private static partial Regex ReferencePattern();

    // As referências são internas: se o modelo escrever uma para o paciente, ela sai do texto.
    public static string RemoveFrom(string text) => ReferencePattern().Replace(text, "").Trim();

    public string Of(ServiceInfo service) => Reference(Prefixes["serviceId"], service.ServiceId);

    public string Of(ProfessionalInfo professional) => Reference(Prefixes["professionalId"], professional.ProfessionalId);

    public string Of(PatientInfo patient) => Reference(Prefixes["patientId"], patient.PatientId);

    public string Of(MyAppointmentInfo appointment) => Reference(Prefixes["appointmentId"], appointment.AppointmentId);

    public string OwnerOf(MyAppointmentInfo appointment) => Reference(Prefixes["patientId"], appointment.PatientId);

    // As referências que valem para um argumento, com o que cada uma é. Entram no erro de um id inventado: o modelo não
    // guarda ids de uma mensagem para a outra e costuma inventar um. Só o que é deste contato e desta clínica.
    public async Task<string?> DescribeOptionsAsync(string argument, SchedulingTools tools)
    {
        var options = argument switch
        {
            "serviceId" => (await tools.ListarServicosAsync()).Data?.Select(s => $"{Of(s)} ({s.Name})"),
            "professionalId" => (await tools.ListarProfissionaisAsync()).Data?.Select(p => $"{Of(p)} ({p.Name})"),
            "patientId" => (await tools.ListarPacientesAsync()).Data?.Select(p => $"{Of(p)} ({p.Name})"),
            "appointmentId" => (await tools.ListarMinhasConsultasAsync()).Data?.Select(a =>
                $"{Of(a)} ({a.ServiceName}, {OwnerOf(a)} = {a.PatientName}, {a.Start}, {a.Status})"),
            _ => null
        };

        if (options is null)
            return null;

        var list = string.Join("; ", options);
        return list.Length == 0
            ? "Não há nenhum disponível."
            : $"Valores que existem: {list}. Chame esta ferramenta de novo agora, com o valor certo.";
    }

    // Resultado da ferramenta como o modelo vai ver.
    public object? Shorten(object? result)
    {
        if (result is null)
            return null;

        var node = JsonNode.Parse(ToolExecutionGuard.ToJson(result).GetRawText());
        return Shorten(node) ? JsonSerializer.SerializeToElement(node, AIJsonUtilities.DefaultOptions) : result;
    }

    // Argumentos do modelo com os ids de verdade. O que não for uma referência conhecida segue como veio e é
    // recusado pelo ToolArgumentValidator.
    public AIFunctionArguments Resolve(AIFunctionArguments arguments)
    {
        var resolved = new AIFunctionArguments(arguments) { Services = arguments.Services, Context = arguments.Context };

        foreach (var (name, value) in arguments)
        {
            var text = value as string ?? (value is JsonElement { ValueKind: JsonValueKind.String } json ? json.GetString() : null);

            if (text is not null && Prefixes.TryGetValue(name, out var prefix) &&
                text.Trim().StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase) &&
                _ids.TryGetValue(text.Trim(), out var id))
                resolved[name] = JsonSerializer.SerializeToElement(id);
        }

        return resolved;
    }

    // Os ids aparecem no esquema como texto comum, sem "format": "uuid".
    public static JsonElement DescribeAsText(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText())!;

        if (node["properties"] is JsonObject properties)
        {
            foreach (var (name, property) in properties)
            {
                if (Prefixes.ContainsKey(name))
                    (property as JsonObject)?.Remove("format");
            }
        }

        return JsonSerializer.SerializeToElement(node);
    }

    // Devolve se trocou algum id.
    private bool Shorten(JsonNode? node)
    {
        var changed = false;

        if (node is JsonArray array)
        {
            foreach (var item in array)
                changed |= Shorten(item);
        }
        else if (node is JsonObject obj)
        {
            foreach (var (name, value) in obj.ToList())
            {
                if (Prefixes.TryGetValue(name, out var prefix) && value is JsonValue && Guid.TryParse(value.ToString(), out var id))
                {
                    obj[name] = Reference(prefix, id);
                    changed = true;
                }
                else
                {
                    changed |= Shorten(value);
                }
            }
        }

        return changed;
    }

    private string Reference(string prefix, Guid id)
    {
        var known = _ids.FirstOrDefault(pair => pair.Value == id).Key;

        if (known is not null)
            return known;

        var reference = $"{prefix}-{_ids.Keys.Count(key => key.StartsWith(prefix, StringComparison.Ordinal)) + 1}";
        _ids[reference] = id;
        return reference;
    }
}
