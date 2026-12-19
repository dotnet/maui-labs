using System.Text;
using System.Text.Json;

namespace Microsoft.Maui.DevFlow.Blazor;

/// <summary>
/// Correlates CDP commands forwarded to chobitsu with their replies. Every forwarded command
/// gets a bridge-unique wire id so a late reply, a retried command or a CDP event can never be
/// returned as the answer to a different command; the caller's own id is restored on the reply.
/// </summary>
internal static class CdpWireMessage
{
    internal static string WithId(string cdpJson, int wireId)
    {
        using var document = JsonDocument.Parse(cdpJson, new JsonDocumentOptions { MaxDepth = int.MaxValue });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new JsonException("A CDP command must be a JSON object.");
        return WriteWithId(document.RootElement, wireId);
    }

    /// <summary>
    /// Returns <paramref name="reply"/> with its id replaced by <paramref name="callerId"/>, or an
    /// error payload when the reply does not carry <paramref name="wireId"/>.
    /// </summary>
    internal static string RestoreId(string reply, int wireId, int callerId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(reply, new JsonDocumentOptions { MaxDepth = int.MaxValue });
        }
        catch (JsonException)
        {
            return MismatchError(callerId);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("id", out var idProp)
                || idProp.ValueKind != JsonValueKind.Number
                || !idProp.TryGetInt32(out var replyId)
                || replyId != wireId)
            {
                return MismatchError(callerId);
            }

            return wireId == callerId ? reply : WriteWithId(root, callerId);
        }
    }

    internal static string CreateCancelScript(int wireId) =>
        "(function(){var b=window.__devflowCdp;if(b){delete b.pending[" + wireId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "];delete b.replies[" + wireId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "];}})();";

    private static string MismatchError(int callerId) =>
        $"{{\"id\":{callerId},\"error\":{{\"message\":\"CDP reply did not match the request id\"}}}}";

    private static string WriteWithId(JsonElement root, int id)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            foreach (var property in root.EnumerateObject())
            {
                if (property.NameEquals("id"))
                    continue;
                writer.WritePropertyName(property.Name);
                writer.WriteRawValue(property.Value.GetRawText(), skipInputValidation: true);
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
