using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Airhand;

/// Talks to OpenAI's Codex app-server, which holds the ChatGPT sign-in. We never read its sign-in file.
sealed class Codex : IDisposable
{
    // Codex would otherwise bring its own tools, which act without our checks. The model gets the desktop tool only.
    static readonly string[] Off =
    [
        "model_provider=\"openai\"", "web_search=\"disabled\"", "features.shell_tool=false", "features.apps=false", "features.plugins=false",
        "features.hooks=false", "features.multi_agent=false", "features.goals=false", "features.memories=false", "features.view_image=false",
        "features.image_generation=false", "features.sleep_tool=false", "skills.include_instructions=false", "include_permissions_instructions=false",
        "tools.experimental_request_user_input.enabled=false", "notify=[]",
    ];

    readonly Process process;
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> waiting = new();
    readonly Lock writing = new();
    int seq;
    volatile bool closed;

    /// method, params, and the id if it wants an answer.
    public event Action<string, JsonElement, JsonElement?>? Received;
    public event Action? Closed;

    public static string? Find()
    {
        var here = AppContext.BaseDirectory;
        const string name = "codex-app-server-x86_64-pc-windows-msvc.exe";
        var places = new List<string> { Path.Combine(here, "codex", name) };
        // From source, it's in tools beside src.
        for (var d = new DirectoryInfo(here); d is not null; d = d.Parent) places.Add(Path.Combine(d.FullName, "tools", "codex", name));
        return places.FirstOrDefault(File.Exists);
    }

    public Codex()
    {
        var file = Find() ?? throw new StepFailed("The ChatGPT connector is missing. Install " + Product.Name + " again.");
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetTempPath(),
        };
        foreach (var s in Off) { info.ArgumentList.Add("-c"); info.ArgumentList.Add(s); }
        process = Process.Start(info) ?? throw new StepFailed("The ChatGPT connector didn't start.");
        Children.Add(process);
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) LastError = e.Data; };
        process.BeginErrorReadLine();
        _ = Task.Run(ReadAsync);
    }

    /// The connector's own last complaint, for the self-test only.
    public string LastError { get; private set; } = "";

    async Task ReadAsync()
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                JsonElement m;
                try { using var d = JsonDocument.Parse(line); m = d.RootElement.Clone(); }
                catch (JsonException) { continue; }
                if (m.ValueKind != JsonValueKind.Object) continue;
                JsonElement? id = m.TryGetProperty("id", out var i) ? i : null;
                if (m.TryGetProperty("method", out var method))
                    Received?.Invoke(method.GetString()!, m.TryGetProperty("params", out var p) ? p : default, id);
                else if (id is { ValueKind: JsonValueKind.Number } n && waiting.TryRemove(n.GetInt32(), out var w))
                {
                    if (m.TryGetProperty("error", out var e)) w.TrySetException(new StepFailed(Explain(e)));
                    else w.TrySetResult(m.TryGetProperty("result", out var r) ? r : default);
                }
            }
        }
        catch (Exception) { /* The pipe closed. */ }
        closed = true;
        foreach (var w in waiting.Values) w.TrySetException(new StepFailed("The ChatGPT connection closed."));
        Closed?.Invoke();
    }

    /// Plain words for what went wrong. Codex's own can hold folders and request numbers.
    public static string Explain(JsonElement error)
    {
        var raw = error.ValueKind == JsonValueKind.Object ? error.GetRawText() : "";
        bool Has(params string[] words) => words.Any(w => raw.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("unauthorized", "401", "relogin", "sign in again")) return "Please sign in with ChatGPT again.";
        if (Has("usageLimit", "usage limit", "LimitExceeded", "429")) return "You've reached your ChatGPT plan's limit for now. Try again later.";
        if (Has("Overloaded", "Unavailable", "internalServerError", "503")) return "ChatGPT is busy. Try again in a moment.";
        if (Has("model_not_found", "not supported when using Codex")) return "That model isn't available on your plan. Choose another in Settings.";
        if (Has("httpConnection", "responseStream", "dns", "timed out")) return "Couldn't reach ChatGPT. Check your network.";
        var text = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) ? m.GetString() : null;
        return string.IsNullOrWhiteSpace(text) ? "ChatGPT couldn't answer." : text.Length > 200 ? text[..200] : text;
    }

    void Write(object message)
    {
        if (closed) throw new StepFailed("The ChatGPT connection closed.");
        lock (writing) { process.StandardInput.WriteLine(JsonSerializer.Serialize(message)); process.StandardInput.Flush(); }
    }

    public async Task<JsonElement> AskAsync(string method, object? args = null, int timeoutMs = 30000)
    {
        int id = Interlocked.Increment(ref seq);
        var w = waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Write(new { id, method, @params = args ?? new { } });
        try { return await w.Task.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs)); }
        catch (TimeoutException) { throw new StepFailed("ChatGPT took too long to answer."); }
        finally { waiting.TryRemove(id, out _); }
    }

    public void Answer(JsonElement id, object result) => Write(new { id, result });
    public void Refuse(JsonElement id) => Write(new { id, error = new { code = -32601, message = "Unsupported request" } });

    public async Task OpenAsync()
    {
        await AskAsync("initialize", new
        {
            clientInfo = new { name = Product.Name.ToLowerInvariant(), title = Product.Name, version = Product.Version },
            capabilities = new { experimentalApi = true },
        });
        Write(new { method = "initialized", @params = new { } });
    }

    /// The plan, such as "plus", or null if nobody is signed in.
    public async Task<string?> PlanAsync()
    {
        var r = await AskAsync("account/read", new { refreshToken = false });
        if (!r.TryGetProperty("account", out var a) || a.ValueKind != JsonValueKind.Object || a.GetProperty("type").GetString() != "chatgpt") return null;
        return a.TryGetProperty("planType", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "unknown";
    }

    /// Opens OpenAI's own sign-in page in the browser and waits for the person to finish there.
    public async Task SignInAsync(CancellationToken stop)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void On(string method, JsonElement p, JsonElement? _)
        {
            if (method == "account/login/completed") done.TrySetResult(p.TryGetProperty("success", out var s) && s.GetBoolean());
        }
        Received += On;
        try
        {
            var r = await AskAsync("account/login/start", new { type = "chatgpt" });
            var url = new Uri(r.GetProperty("authUrl").GetString()!);
            if (url.Scheme != "https" || !(url.Host == "auth.openai.com" || url.Host.EndsWith(".openai.com"))) throw new StepFailed("The sign-in address wasn't OpenAI's.");
            using var _ = Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            if (!await done.Task.WaitAsync(TimeSpan.FromMinutes(5), stop)) throw new StepFailed("The sign-in didn't finish.");
        }
        catch (TimeoutException) { throw new StepFailed("The sign-in took too long. Try again."); }
        finally { Received -= On; }
    }

    public sealed record Model(string Id, string Name);

    /// Models that can see pictures, in Codex's own order.
    public async Task<List<Model>> ModelsAsync()
    {
        var r = await AskAsync("model/list");
        var list = new List<Model>();
        foreach (var m in r.GetProperty("data").EnumerateArray())
        {
            if (m.TryGetProperty("hidden", out var h) && h.ValueKind == JsonValueKind.True) continue;
            if (m.TryGetProperty("inputModalities", out var i) && i.ValueKind == JsonValueKind.Array && !i.EnumerateArray().Any(x => x.GetString() == "image")) continue;
            var id = m.GetProperty("id").GetString()!;
            list.Add(new(id, m.TryGetProperty("displayName", out var n) ? n.GetString() ?? id : id));
        }
        return list;
    }

    /// The person's own Codex servers would add tools. They can only be turned off by name.
    public async Task<JsonObject> ServersOffAsync()
    {
        var r = await AskAsync("config/read", new { cwd = Path.GetTempPath() });
        var off = new JsonObject();
        if (r.TryGetProperty("config", out var c) && c.TryGetProperty("mcp_servers", out var s) && s.ValueKind == JsonValueKind.Object)
            foreach (var p in s.EnumerateObject()) off[p.Name] = new JsonObject { ["enabled"] = false };
        return off;
    }

    public void Dispose()
    {
        closed = true;
        try { process.StandardInput.Close(); if (!process.WaitForExit(800)) process.Kill(true); }
        catch (Exception) { /* It already left. */ }
        process.Dispose();
    }
}
