using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ClinicAgent.Application.Assistant;

// Confere, antes de qualquer registro ou execução, se os argumentos enviados pelo modelo existem e têm o tipo certo.
// Assim um id inventado ("1", "Ana") volta como erro explicado e o modelo pode corrigir, em vez de virar uma
// operação com resultado desconhecido. As regras de negócio continuam nos casos de uso.
public static class ToolArgumentValidator
{
    public sealed record InvalidArgument(string Name, string Message);

    // Null = tudo certo. A mensagem não repete o valor recebido.
    public static InvalidArgument? Validate(AIFunction function, AIFunctionArguments arguments)
    {
        foreach (var parameter in function.UnderlyingMethod?.GetParameters() ?? [])
        {
            if (parameter.ParameterType == typeof(AIFunctionArguments) || parameter.ParameterType == typeof(CancellationToken))
                continue;

            var hasValue = arguments.TryGetValue(parameter.Name!, out var value) &&
                           value is not (null or JsonElement { ValueKind: JsonValueKind.Null });

            if (!hasValue)
            {
                if (!parameter.HasDefaultValue)
                    return new InvalidArgument(parameter.Name!, $"Nada foi feito: falta o argumento '{parameter.Name}'.");

                // Um null explícito não vale como "não informado" para um número.
                arguments.Remove(parameter.Name!);
                continue;
            }

            if (!CanConvert(value!, parameter.ParameterType, function.JsonSerializerOptions))
                return new InvalidArgument(parameter.Name!,
                    $"Nada foi feito: o argumento '{parameter.Name}' é inválido. {Hint(parameter)}".TrimEnd());
        }

        return null;
    }

    private static bool CanConvert(object value, Type type, JsonSerializerOptions options)
    {
        if (type.IsInstanceOfType(value))
            return value is not Guid id || id != Guid.Empty;

        try
        {
            var json = value as JsonElement? ?? JsonSerializer.SerializeToElement(value, options);
            return json.Deserialize(options.GetTypeInfo(type)) switch
            {
                null => false,
                Guid id => id != Guid.Empty,
                _ => true
            };
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or FormatException)
        {
            return false;
        }
    }

    private static string Hint(ParameterInfo parameter) => Type.GetTypeCode(parameter.ParameterType) switch
    {
        _ when parameter.ParameterType == typeof(DateOnly) => "Use o formato yyyy-MM-dd.",
        TypeCode.DateTime => "Use o formato yyyy-MM-ddTHH:mm.",
        TypeCode.Boolean => "Use true ou false.",
        TypeCode.Int32 => "Use um número inteiro.",
        _ => ""
    };
}
