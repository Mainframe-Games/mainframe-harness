using System.Text.Json;
using System.Text.Json.Nodes;

namespace MainframeHarness.Core.Codex;

/// <summary>The JSON lines of <c>codex app-server</c>: JSON-RPC 2.0 without its "jsonrpc" member.</summary>
internal static class CodexJson
{
    public static string Request(long id, string method, JsonObject parameters) =>
        new JsonObject { ["method"] = method, ["id"] = id, ["params"] = parameters }.ToJsonString();

    public const string Initialized = "{\"method\":\"initialized\"}";

    public static JsonObject InitializeParams() => new()
    {
        ["clientInfo"] = new JsonObject { ["name"] = "mainframe_harness", ["title"] = "Mainframe Harness", ["version"] = "1.0" },
    };

    /// <summary>One line as an object that outlives its document; null for anything else.</summary>
    public static JsonElement? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonElement Element(JsonNode node) => Parse(node.ToJsonString())!.Value;

    public static JsonElement? Get(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

    public static string? Str(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public static long Long(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var n) ? n : 0;

    /// <summary>The elements of an array member; none when it is missing or something else.</summary>
    public static IEnumerable<JsonElement> Each(this JsonElement e, string name) =>
        e.Get(name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
}
