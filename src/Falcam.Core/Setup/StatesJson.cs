using System.Text.Json;
using System.Text.Json.Serialization;

namespace Falcam.Core.Setup;

/// <summary>
/// Reads and writes states by name. A name this FalCam does not know, from a newer one, is passed over, so
/// that it cannot cost the user the library it stands in.
/// </summary>
internal sealed class StatesJson : JsonConverter<AircraftStates>
{
    private const string Values = "values";

    public override AircraftStates? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using JsonDocument all = JsonDocument.ParseValue(ref reader);
        if (all.RootElement.ValueKind != JsonValueKind.Object || !all.RootElement.TryGetProperty(Values, out JsonElement values) || values.ValueKind != JsonValueKind.Object) return null;
        AircraftStates states = AircraftStates.InFlight;
        foreach (JsonProperty p in values.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.Number && Enum.TryParse(p.Name, out StateControl c) && Enum.IsDefined(c)) states = states.Set(c, p.Value.GetDouble());
        }
        return states;
    }

    public override void Write(Utf8JsonWriter writer, AircraftStates value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteStartObject(Values);
        foreach ((StateControl c, double v) in value.Values) writer.WriteNumber(c.ToString(), v);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
