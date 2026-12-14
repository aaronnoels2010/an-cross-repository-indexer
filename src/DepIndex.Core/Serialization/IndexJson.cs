using System.Text.Json;
using System.Text.Json.Serialization;
using DepIndex.Core.Model;

namespace DepIndex.Core.Serialization;

/// <summary>JSON settings for stored parse results and reports. Kinds are written as plain strings.</summary>
public static class IndexJson
{
    public static readonly JsonSerializerOptions Options = Create(indented: false);

    public static readonly JsonSerializerOptions Indented = Create(indented: true);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = indented };
        options.Converters.Add(new KindConverter<NodeKind>(v => new NodeKind(v), k => k.Value));
        options.Converters.Add(new KindConverter<EdgeKind>(v => new EdgeKind(v), k => k.Value));
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    private sealed class KindConverter<T>(Func<string, T> create, Func<T, string> value) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            create(reader.GetString() ?? string.Empty);

        public override void Write(Utf8JsonWriter writer, T kind, JsonSerializerOptions options) =>
            writer.WriteStringValue(value(kind));

        public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            create(reader.GetString() ?? string.Empty);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, T kind, JsonSerializerOptions options) =>
            writer.WritePropertyName(value(kind));
    }
}
