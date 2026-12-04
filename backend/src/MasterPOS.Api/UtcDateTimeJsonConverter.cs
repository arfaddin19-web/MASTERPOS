using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MasterPOS.Api;

/// <summary>
/// Serializes a DateTime as a round-trip UTC instant (trailing 'Z').
/// All persisted timestamps in the system are UTC wall-clock, but EF loads
/// datetime2 columns as Kind=Unspecified, which default System.Text.Json
/// wiring would emit without a zone designator. Clients that parse the raw
/// string then interpret it as local time and skew every display. Emit an
/// explicit UTC 'Z' so consumers always parse the true instant.
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.GetDateTime();

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture));
}

/// <summary>Nullable counterpart of <see cref="UtcDateTimeJsonConverter"/>.</summary>
public sealed class UtcNullableDateTimeJsonConverter : JsonConverter<DateTime?>
{
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.Null ? null : reader.GetDateTime();

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStringValue(DateTime.SpecifyKind(value.Value, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture));
    }
}