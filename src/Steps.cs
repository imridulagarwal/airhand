using System.Text.Json;
using System.Text.Json.Serialization;

namespace Airhand;

/// One thing the model asks for. Places are on the scale of the latest picture (see Shot).
sealed record Step
{
    [JsonPropertyName("action")] public string Action { get; init; } = "";
    [JsonPropertyName("ref")] public string? Ref { get; init; }
    [JsonPropertyName("x")] public double? X { get; init; }
    [JsonPropertyName("y")] public double? Y { get; init; }
    [JsonPropertyName("x2")] public double? X2 { get; init; }
    [JsonPropertyName("y2")] public double? Y2 { get; init; }
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("amount")] public int? Amount { get; init; }
    [JsonPropertyName("effect")] public string? Effect { get; init; }
    /// The browser for an address, if the person named one. Only our own code sets it.
    [JsonIgnore] public string? With { get; init; }

    public bool Draws => Action is "circle" or "box" or "arrow" or "label" or "clear";
}

static class Steps
{
    public const int Most = 8;

    static readonly string[] Actions =
        ["click", "double_click", "right_click", "drag", "scroll", "type", "key", "open", "wait", "circle", "box", "arrow", "label", "clear"];
    static readonly string[] Effects = ["none", "send", "buy", "delete", "submit", "security"];

    public const string ToolName = "desktop";
    public const string ToolDescription =
        "Runs steps in order on the user's Windows desktop, then returns the new screen. Prefer ref from the control list over x,y. x and y are pixels in the latest picture, from its top left. " +
        "click/double_click/right_click: ref or x,y. drag: x,y to x2,y2. scroll: amount in wheel notches, positive is down, optional x,y. " +
        "type: text at the caret. key: a shortcut in text, such as ctrl+s or enter. open: an app name, https address or folder in text. wait: amount in ms. " +
        "Drawing never touches apps: circle or box around ref or x,y,x2,y2; arrow from x,y to x2,y2; label with text at x,y; clear removes drawings.";

    public static readonly object Schema = new
    {
        type = "object",
        additionalProperties = false,
        required = new[] { "steps" },
        properties = new
        {
            steps = new
            {
                type = "array",
                minItems = 1,
                maxItems = Most,
                items = new
                {
                    type = "object",
                    additionalProperties = false,
                    required = new[] { "action", "effect" },
                    properties = new
                    {
                        action = new { type = "string", @enum = Actions },
                        @ref = new { type = "string" },
                        x = new { type = "number" },
                        y = new { type = "number" },
                        x2 = new { type = "number" },
                        y2 = new { type = "number" },
                        text = new { type = "string" },
                        amount = new { type = "integer" },
                        effect = new { type = "string", @enum = Effects, description = "What this step causes outside this computer or for good. none if nothing." },
                    },
                },
            },
        },
    };

    public static List<Step> Parse(JsonElement arguments)
    {
        List<Step>? steps;
        try
        {
            steps = arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("steps", out var s) ? s.Deserialize<List<Step>>() : null;
        }
        catch (JsonException) { steps = null; }
        if (steps is null || steps.Count is 0 or > Most) throw new StepFailed($"Give steps as a list of 1 to {Most} actions.");
        foreach (var s in steps) Check(s);
        return steps;
    }

    public static void Check(Step s)
    {
        if (!Actions.Contains(s.Action)) throw new StepFailed($"Unknown action \"{s.Action}\".");
        if (s.Effect is not null && !Effects.Contains(s.Effect)) throw new StepFailed("Unknown effect.");
        foreach (var v in new[] { s.X, s.Y, s.X2, s.Y2 })
            if (v is < 0 or > 20000 || (v is double d && !double.IsFinite(d))) throw new StepFailed("Places must be inside the latest picture.");
        bool at = s.X is not null && s.Y is not null, to = s.X2 is not null && s.Y2 is not null;
        var wrong = s.Action switch
        {
            "click" or "double_click" or "right_click" => at || s.Ref is not null ? null : "needs ref or x,y",
            "drag" or "arrow" => at && to ? null : "needs x,y and x2,y2",
            "circle" or "box" => s.Ref is not null || (at && to) ? null : "needs ref or x,y,x2,y2",
            "label" => at && !string.IsNullOrWhiteSpace(s.Text) ? null : "needs text and x,y",
            "type" or "key" or "open" => string.IsNullOrEmpty(s.Text) ? "needs text" : null,
            "scroll" => s.Amount is null or 0 or < -60 or > 60 ? "needs amount from -60 to 60" : null,
            _ => null,
        };
        if (wrong is not null) throw new StepFailed($"{s.Action} {wrong}.");
        if (s.Text?.Length > 4000) throw new StepFailed("Type at most 4000 characters in one step.");
    }
}
