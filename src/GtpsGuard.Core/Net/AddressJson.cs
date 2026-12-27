using System.Text.Json;
using System.Text.Json.Serialization;

namespace GtpsGuard.Net;

internal sealed class AddressRangeJson : JsonConverter<AddressRange>
{
    public override AddressRange Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && AddressRange.TryParse(reader.GetString()!, out var range, out _)
            ? range
            : throw new JsonException();

    public override void Write(Utf8JsonWriter writer, AddressRange range, JsonSerializerOptions options) =>
        writer.WriteStringValue(range.ToString());
}

internal sealed class ClientAddressJson : JsonConverter<ClientAddress>
{
    public override ClientAddress Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && ClientAddress.TryParse(reader.GetString()!, out var address)
            ? address
            : throw new JsonException();

    public override void Write(Utf8JsonWriter writer, ClientAddress address, JsonSerializerOptions options) =>
        writer.WriteStringValue(address.ToString());
}
