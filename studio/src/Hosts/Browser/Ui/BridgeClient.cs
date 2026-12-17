using System.Text.Json;

namespace AakStudio.Browser.Ui;

/// <summary>How a call to the bridge ended. Transport failure, timeout and an unreadable answer are never success.</summary>
internal enum BridgeOutcome
{
    Data,
    ApiError,
    Disconnected,
    TimedOut,
    InvalidResponse,
}

/// <summary>One answer of the bridge: its data as raw JSON, or why there is none.</summary>
internal sealed record BridgeAnswer(BridgeOutcome Outcome, int Status, string Data = "", string ErrorCode = "", string ErrorMessage = "")
{
    public bool HasData => Outcome == BridgeOutcome.Data;
}

/// <summary>
/// The `aak studio` API v1 envelope over <see cref="StudioBrowser.Api"/>. It checks the envelope version and shape and
/// hands the data on untouched; the validation report inside it is read by the reports module.
/// </summary>
internal static class BridgeClient
{
    public const int ApiVersion = 1;

    public static void GetSession(Action<BridgeAnswer> done) => Call("GET", "/session", "", done);

    public static void StartValidation(bool strict, string baseRef, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("strict", strict);
            if (baseRef.Trim().Length > 0) writer.WriteString("baseRef", baseRef.Trim());
            writer.WriteEndObject();
        }
        Call("POST", "/validations", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void GetValidation(string id, Action<BridgeAnswer> done) => Call("GET", "/validations/" + Uri.EscapeDataString(id), "", done);

    public static void CancelValidation(string id, Action<BridgeAnswer> done) => Call("DELETE", "/validations/" + Uri.EscapeDataString(id), "", done);

    public static void GetTasks(Action<BridgeAnswer> done) => Call("GET", "/tasks", "", done);

    public static void GetTask(string id, Action<BridgeAnswer> done) => Call("GET", "/tasks/" + Uri.EscapeDataString(id), "", done);

    public static void PrepareFeatureAreas(string module, IReadOnlyList<string> areas, string baseRef, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("module", module);
            writer.WriteStartArray("featureAreas");
            foreach (var area in areas) writer.WriteStringValue(area);
            writer.WriteEndArray();
            if (baseRef.Trim().Length > 0) writer.WriteString("baseRef", baseRef.Trim());
            writer.WriteEndObject();
        }
        Call("POST", "/edits/feature-areas", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void ApplyEdit(string id, string originalDigest, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("confirm", true);
            writer.WriteString("originalDigest", originalDigest);
            writer.WriteEndObject();
        }
        Call("POST", "/edits/" + Uri.EscapeDataString(id) + "/apply", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void GetGovernance(Action<BridgeAnswer> done) => Call("GET", "/governance", "", done);

    public static void ReviewTemplate(IReadOnlyList<string> fingerprints, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("fingerprints");
            foreach (var fingerprint in fingerprints) writer.WriteStringValue(fingerprint);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        Call("POST", "/governance/review-template", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void WaiverDraft(string rule, string scope, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("rule", rule);
            writer.WriteString("scope", scope);
            writer.WriteEndObject();
        }
        Call("POST", "/governance/waiver-draft", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void PreviewSetup(IReadOnlyDictionary<string, string> options, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in options) writer.WriteString(name, value);
            writer.WriteEndObject();
        }
        Call("POST", "/setup/preview", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    public static void ApplySetup(string id, Action<BridgeAnswer> done) =>
        Call("POST", "/setup/" + Uri.EscapeDataString(id) + "/apply", "{\"confirm\":true}", done);

    public static void GetArchitecture(Action<BridgeAnswer> done) => Call("GET", "/architecture", "", done);

    public static void GetImpact(string path, Action<BridgeAnswer> done)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("path", path);
            writer.WriteEndObject();
        }
        Call("POST", "/impact", System.Text.Encoding.UTF8.GetString(stream.ToArray()), done);
    }

    private static void Call(string method, string path, string body, Action<BridgeAnswer> done) =>
        StudioBrowser.Api(method, path, body, (status, text, failure) => done(Interpret(status, text, failure)));

    internal static BridgeAnswer Interpret(int status, string text, string failure)
    {
        if (failure == "timeout") return new(BridgeOutcome.TimedOut, status);
        if (failure.Length > 0 || status == 0) return new(BridgeOutcome.Disconnected, status);
        if (string.IsNullOrWhiteSpace(text)) return new(BridgeOutcome.InvalidResponse, status);
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("apiVersion", out var version) || !version.TryGetInt32(out var number) || number != ApiVersion)
            {
                return new(BridgeOutcome.InvalidResponse, status);
            }
            if (status is >= 200 and < 300 && root.TryGetProperty("data", out var data))
            {
                return new(BridgeOutcome.Data, status, data.GetRawText());
            }
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                return new(BridgeOutcome.ApiError, status, "",
                    error.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "",
                    error.TryGetProperty("message", out var message) ? message.GetString() ?? "" : "");
            }
            return new(BridgeOutcome.InvalidResponse, status);
        }
        catch (JsonException)
        {
            return new(BridgeOutcome.InvalidResponse, status);
        }
    }
}
