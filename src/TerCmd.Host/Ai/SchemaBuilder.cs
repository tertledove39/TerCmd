using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Management.Automation;
using System.Reflection;
using System.Text.Json.Nodes;
using TerCmd.Host.Ai;

namespace TerCmd.Host.Ai;

/// <summary>Builds JSON schemas from -As shapes, CLR types and raw schema files.</summary>
public static class SchemaBuilder
{
    private static readonly Dictionary<string, string> TypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["string"] = "string",
        ["text"] = "string",
        ["int"] = "integer",
        ["int32"] = "integer",
        ["integer"] = "integer",
        ["long"] = "integer",
        ["int64"] = "integer",
        ["double"] = "number",
        ["float"] = "number",
        ["number"] = "number",
        ["decimal"] = "number",
        ["bool"] = "boolean",
        ["boolean"] = "boolean",
        ["datetime"] = "string",
        ["date"] = "string",
        ["guid"] = "string",
        ["uri"] = "string",
        ["object"] = "object",
        ["any"] = "any",
        ["json"] = "any",
    };

    public static AiOutputSpec FromAs(object? asValue, string? schemaPath)
    {
        if (schemaPath is { Length: > 0 })
        {
            var schema = LoadSchemaFile(schemaPath);
            return AiOutputSpec.Json(schema, $"schema:{Path.GetFileName(schemaPath)}");
        }

        switch (asValue)
        {
            case null:
                return AiOutputSpec.Text();

            case string text:
                return FromTypeName(text);

            case Type clrType:
                return FromClrType(clrType);

            case IDictionary dictionary:
                return AiOutputSpec.Json(FromShape(dictionary), "shape");

            case PSObject psObject when psObject.BaseObject is IDictionary dict:
                return AiOutputSpec.Json(FromShape(dict), "shape");

            case PSObject psObject when psObject.BaseObject is Type type:
                return FromClrType(type);

            default:
                return AiOutputSpec.Text();
        }
    }

    public static AiOutputSpec FromTypeName(string raw)
    {
        var name = raw.Trim();
        if (name.Length == 0)
        {
            return AiOutputSpec.Text();
        }

        var lower = name.ToLowerInvariant();
        if (lower is "json" or "object" or "pscustomobject" or "table" or "array" or "list")
        {
            return AiOutputSpec.Json(null, lower);
        }

        if (lower is "text" or "string" or "markdown" or "md")
        {
            return lower is "text" or "markdown" or "md" ? AiOutputSpec.Text() : AiOutputSpec.Json(ScalarSchema("string"), "string");
        }

        if (lower.EndsWith("[]", StringComparison.Ordinal))
        {
            var item = ScalarSchema(lower[..^2]) ?? AnySchema();
            return AiOutputSpec.Json(new JsonObject
            {
                ["type"] = "array",
                ["items"] = item,
            }, $"{lower[..^2]}[]");
        }

        var scalar = ScalarSchema(lower);
        return scalar is not null ? AiOutputSpec.Json(scalar, lower) : AiOutputSpec.Json(null, lower);
    }

    public static AiOutputSpec FromClrType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (TryScalarForClr(underlying, out var schema))
        {
            return new AiOutputSpec
            {
                Mode = AiOutputMode.ClrType,
                Schema = schema,
                ClrType = underlying,
                Description = underlying.Name,
            };
        }

        if (underlying.IsArray)
        {
            var itemType = underlying.GetElementType()!;
            var itemSpec = FromClrType(itemType);
            return new AiOutputSpec
            {
                Mode = AiOutputMode.ClrType,
                ClrType = underlying,
                Schema = new JsonObject { ["type"] = "array", ["items"] = itemSpec.Schema ?? AnySchema() },
                Description = underlying.Name,
            };
        }

        if (underlying.IsGenericType && underlying.GetGenericArguments().Length == 1 &&
            (underlying.GetGenericTypeDefinition() == typeof(List<>) || underlying.GetGenericTypeDefinition() == typeof(IEnumerable<>)))
        {
            var itemType = underlying.GetGenericArguments()[0];
            var itemSpec = FromClrType(itemType);
            return new AiOutputSpec
            {
                Mode = AiOutputMode.ClrType,
                ClrType = underlying,
                Schema = new JsonObject { ["type"] = "array", ["items"] = itemSpec.Schema ?? AnySchema() },
                Description = underlying.Name,
            };
        }

        var objectSchema = FromClrObject(underlying, depth: 0);
        return new AiOutputSpec
        {
            Mode = AiOutputMode.ClrType,
            Schema = objectSchema,
            ClrType = underlying,
            Description = underlying.Name,
        };
    }

    public static JsonObject FromShape(IDictionary shape)
    {
        var properties = new JsonObject();
        foreach (DictionaryEntry entry in shape)
        {
            var key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "value";
            properties[key] = PropertySchema(entry.Value);
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(properties.Select(p => (JsonNode)JsonValue.Create(p.Key)!).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    private static JsonNode PropertySchema(object? value)
    {
        switch (value)
        {
            case null:
                return AnySchema();

            case IDictionary nested:
                return FromShape(nested);

            case string typeName:
                return ScalarSchema(typeName) ?? AnySchema();

            default:
                return AnySchema();
        }
    }

    public static JsonObject? ScalarSchema(string typeName)
    {
        var name = typeName.Trim();
        if (!TypeAliases.TryGetValue(name, out var canonical))
        {
            return null;
        }

        return canonical switch
        {
            "string" when name.Equals("datetime", StringComparison.OrdinalIgnoreCase) => new JsonObject
            {
                ["type"] = "string",
                ["format"] = "date-time",
            },
            "string" => new JsonObject { ["type"] = "string" },
            "integer" => new JsonObject { ["type"] = "integer" },
            "number" => new JsonObject { ["type"] = "number" },
            "boolean" => new JsonObject { ["type"] = "boolean" },
            "object" => new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = true,
            },
            _ => AnySchema(),
        };
    }

    public static JsonObject AnySchema() => new();

    private static JsonObject FromClrObject(Type type, int depth)
    {
        var properties = new JsonObject();
        var required = new JsonArray();

        if (depth < 4)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!property.CanRead || property.GetIndexParameters().Length > 0)
                {
                    continue;
                }

                var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                properties[property.Name] = TryScalarForClr(propertyType, out var scalar)
                    ? scalar!
                    : propertyType == typeof(string)
                        ? new JsonObject { ["type"] = "string" }
                        : propertyType.IsArray
                            ? new JsonObject
                            {
                                ["type"] = "array",
                                ["items"] = TryScalarForClr(propertyType.GetElementType()!, out var itemScalar) ? itemScalar! : AnySchema(),
                            }
                            : FromClrObject(propertyType, depth + 1);
                required.Add(property.Name);
            }
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false,
        };
    }

    private static bool TryScalarForClr(Type type, out JsonObject? schema)
    {
        schema = null;
        if (type == typeof(string) || type == typeof(char))
        {
            schema = new JsonObject { ["type"] = "string" };
        }
        else if (type == typeof(bool))
        {
            schema = new JsonObject { ["type"] = "boolean" };
        }
        else if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
                 type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            schema = new JsonObject { ["type"] = "integer" };
        }
        else if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            schema = new JsonObject { ["type"] = "number" };
        }
        else if (type == typeof(DateTime) || type == typeof(DateTimeOffset))
        {
            schema = new JsonObject { ["type"] = "string", ["format"] = "date-time" };
        }
        else if (type == typeof(Guid))
        {
            schema = new JsonObject { ["type"] = "string" };
        }
        else if (type.IsEnum)
        {
            schema = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(Enum.GetNames(type).Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()),
            };
        }

        return schema is not null;
    }

    private static JsonObject LoadSchemaFile(string path)
    {
        var full = Path.GetFullPath(path);
        var json = File.ReadAllText(full);
        return JsonNode.Parse(json) as JsonObject
               ?? throw new InvalidOperationException($"Schema 文件不是 JSON 对象：{full}");
    }
}

/// <summary>Minimal JSON-schema validator supporting the subset we generate.</summary>
public static class SchemaValidator
{
    public static List<string> Validate(JsonNode? value, JsonNode? schema, string path = "$")
    {
        var errors = new List<string>();
        if (schema is not JsonObject s)
        {
            return errors;
        }

        if (s["type"] is JsonValue typeValue)
        {
            var expected = typeValue.GetValue<string>();
            if (!MatchesType(value, expected))
            {
                errors.Add($"{path} 期望类型 {expected}，实际是 {Describe(value)}");
                return errors;
            }
        }

        if (value is JsonObject obj)
        {
            if (s["required"] is JsonArray required)
            {
                foreach (var item in required)
                {
                    var name = item?.GetValue<string>();
                    if (name is not null && !obj.ContainsKey(name))
                    {
                        errors.Add($"{path} 缺少必需字段 {name}");
                    }
                }
            }

            if (s["properties"] is JsonObject properties)
            {
                foreach (var (key, childSchema) in properties)
                {
                    if (obj[key] is { } childValue)
                    {
                        errors.AddRange(Validate(childValue, childSchema, $"{path}.{key}"));
                    }
                }
            }

            if (s["additionalProperties"] is JsonValue additional && additional.TryGetValue<bool>(out var allowed) && !allowed &&
                s["properties"] is JsonObject props)
            {
                foreach (var (key, _) in obj)
                {
                    if (!props.ContainsKey(key))
                    {
                        errors.Add($"{path} 出现未声明字段 {key}");
                    }
                }
            }
        }
        else if (value is JsonArray array && s["items"] is JsonNode itemSchema)
        {
            for (var i = 0; i < array.Count; i++)
            {
                errors.AddRange(Validate(array[i], itemSchema, $"{path}[{i}]"));
            }
        }

        return errors;
    }

    private static bool MatchesType(JsonNode? value, string expected) => expected switch
    {
        "object" => value is JsonObject,
        "array" => value is JsonArray,
        "string" => value is JsonValue v && v.TryGetValue<string>(out _),
        "integer" => value is JsonValue iv && (iv.TryGetValue<long>(out _) || iv.TryGetValue<int>(out _)),
        "number" => value is JsonValue nv && (nv.TryGetValue<double>(out _) || nv.TryGetValue<long>(out _)),
        "boolean" => value is JsonValue bv && bv.TryGetValue<bool>(out _),
        "null" => value is null,
        _ => true,
    };

    private static string Describe(JsonNode? value) => value switch
    {
        null => "null",
        JsonObject => "object",
        JsonArray => "array",
        JsonValue v when v.TryGetValue<bool>(out _) => "boolean",
        JsonValue v when v.TryGetValue<long>(out _) => "integer",
        JsonValue v when v.TryGetValue<double>(out _) => "number",
        JsonValue => "string",
        _ => "unknown",
    };
}
