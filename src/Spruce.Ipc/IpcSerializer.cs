using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Spruce.Ipc;

/// <summary>UTF-8 JSON encoding of <see cref="HelperMessage"/>. Strict: camelCase names, enums as strings,
/// required constructor values and non-nullable annotations enforced.</summary>
public static class IpcSerializer
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static readonly FrozenDictionary<Type, string> OpByType = typeof(HelperMessage)
        .GetCustomAttributes<JsonDerivedTypeAttribute>()
        .ToFrozenDictionary(a => a.DerivedType, a => (string)a.TypeDiscriminator!);

    private static readonly FrozenSet<string> KnownOps = OpByType.Values.ToFrozenSet(StringComparer.Ordinal);

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.General)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            AllowOutOfOrderMetadataProperties = true,     // "op" need not be the first property
            RespectNullableAnnotations = true,            // null for a non-nullable list/string = malformed
            RespectRequiredConstructorParameters = true,  // missing constructor value = malformed
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
            MaxDepth = 16,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    public static string OpNameOf(Type messageType) =>
        OpByType.TryGetValue(messageType, out var op) ? op : throw new ArgumentException($"{messageType.Name} is not a protocol message");

    public static bool IsKnownOp(string op) => KnownOps.Contains(op);

    public static byte[] Serialize(HelperMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Options);

    /// <summary>Parses one frame body. Throws <see cref="IpcProtocolException"/> with UnknownOp or MalformedJson,
    /// carrying the request id when it could be read.</summary>
    public static HelperMessage Deserialize(ReadOnlySpan<byte> utf8Json)
    {
        long id = 0;
        JsonDocument doc;
        try
        {
            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = 16 });
            doc = JsonDocument.ParseValue(ref reader);
        }
        catch (JsonException e)
        {
            throw new IpcProtocolException(IpcErrorCode.MalformedJson, "Frame is not valid JSON: " + e.Message);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new IpcProtocolException(IpcErrorCode.MalformedJson, "Frame must be a JSON object.");

            if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt64(out var parsedId))
                id = parsedId;

            if (!root.TryGetProperty("op", out var opEl) || opEl.ValueKind != JsonValueKind.String)
                throw new IpcProtocolException(IpcErrorCode.MalformedJson, "Frame has no \"op\" string.", id);

            var op = opEl.GetString()!;
            if (!KnownOps.Contains(op))
                throw new IpcProtocolException(IpcErrorCode.UnknownOp, $"Unknown op \"{Truncate(op, 64)}\".", id);

            try
            {
                return root.Deserialize<HelperMessage>(Options)
                    ?? throw new IpcProtocolException(IpcErrorCode.MalformedJson, "Frame decoded to null.", id);
            }
            catch (JsonException e)
            {
                throw new IpcProtocolException(IpcErrorCode.MalformedJson, $"Bad \"{op}\" body: {Truncate(e.Message, 200)}", id);
            }
            catch (NotSupportedException e)
            {
                throw new IpcProtocolException(IpcErrorCode.MalformedJson, $"Bad \"{op}\" body: {Truncate(e.Message, 200)}", id);
            }
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
