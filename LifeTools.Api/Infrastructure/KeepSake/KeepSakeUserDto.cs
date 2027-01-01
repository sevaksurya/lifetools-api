using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LifeTools.Api.Infrastructure.KeepSake;

public sealed record KeepSakeUserDto(
    [property: JsonConverter(typeof(UserIdConverter))] string UserId,
    List<string> Oids,
    string? UserName,
    string? AvatarName,
    string? AvatarUrl,
    DateTimeOffset UpdatedAtUtc);

// KeepSake emits its SQL integer ID. LifeTools uses a string partition key throughout.
internal sealed class UserIdConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number when reader.TryGetInt32(out var id) && id > 0 => id.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.String => reader.GetString()!,
            _ => throw new JsonException("Expected a KeepSake user ID.")
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
