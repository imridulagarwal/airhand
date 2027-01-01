using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Airhand;

/// What another program wants. Do is null for a question about the state.
sealed record Errand(string From, string? Do, string? Cancel = null);

/// Lets Claude, Codex and other AI tools on this computer hand over tasks. Off until the person switches it on.
/// They start "Airhand.exe --mcp", which speaks their protocol and passes everything on to the running app.
sealed class Remote : IDisposable
{
    static string Pipe => $"{Product.Name}-{Environment.UserName}{(Product.Apart is null ? "" : "-" + Path.GetFileName(Product.Apart.TrimEnd('\\')))}";

    readonly Func<Errand, CancellationToken, Task<string>> handle;
    CancellationTokenSource? open;

    public Remote(Func<Errand, CancellationToken, Task<string>> handle) => this.handle = handle;

    public bool On
    {
        get => open is not null;
        set
        {
            if (value == On) return;
            if (!value) { open!.Cancel(); open = null; return; }
            open = new();
            _ = ListenAsync(open.Token);
        }
    }

    async Task ListenAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            // Only programs of this person can connect, and only from this computer.
            try { pipe = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { try { await Task.Delay(3000, stop); } catch (OperationCanceledException) { return; } continue; }
            try { await pipe.WaitForConnectionAsync(stop); }
            catch (Exception) { pipe.Dispose(); continue; }
            _ = ServeAsync(pipe, stop);
        }
    }

    async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(stop);
        try
        {
            using var _ = pipe;
            using var from = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, true);
            using var to = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            if (await from.ReadLineAsync(stop) is not { Length: < 20000 } line || JsonSerializer.Deserialize<Errand>(line) is not { } errand) return;
            // When the other program goes away, its task ends as well.
            var left = from.ReadLineAsync(gone.Token).AsTask().ContinueWith(x => { if (x.IsCompletedSuccessfully && x.Result is null || x.IsFaulted) try { gone.Cancel(); } catch (ObjectDisposedException) { } });
            string said;
            try { said = await handle(errand, gone.Token); }
            catch (OperationCanceledException) { said = "Cancelled."; }
            catch (Exception e) { said = "Error: " + (e is StepFailed ? e.Message : "Something went wrong."); }
            await to.WriteLineAsync(JsonSerializer.Serialize(said).AsMemory(), stop);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or ObjectDisposedException) { }
        finally { try { gone.Cancel(); } catch (ObjectDisposedException) { } }
    }

    public void Dispose() => On = false;

    // --- The side of the other program: one line of JSON for each message

    static async Task<string> PassAsync(Errand errand, CancellationToken stop)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(1500, stop);
            using var to = new StreamWriter(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            using var from = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, true);
            await to.WriteLineAsync(JsonSerializer.Serialize(errand));
            return await from.ReadLineAsync(stop) is { } line ? JsonSerializer.Deserialize<string>(line) ?? "" : $"Error: {Product.Name} closed the connection.";
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return $"Error: {Product.Name} can't be reached. It must be running, and “Let Claude, Codex and other tools give me tasks” must be on in its settings."; }
    }

    static JsonObject Tool(string name, string says, JsonObject properties, params string[] required) => new() { ["name"] = name, ["description"] = says, ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]), ["additionalProperties"] = false } };

    static JsonArray Tools() =>
    [
        Tool("airhand_do", "Asks Airhand to do one thing on this Windows computer, such as opening an app, searching a website, clicking a named button or making an Excel, Word or PowerPoint file. Airhand uses a model on the computer and asks its user before the task starts and before risky steps. Returns what happened when it is over. One clear request at a time works best.", new JsonObject { ["request"] = new JsonObject { ["type"] = "string", ["description"] = "What to do, in plain words, as a person would say it. At most 1000 characters." } }, "request"),
        Tool("airhand_status", "Lists the tasks that Airhand is working on.", []),
        Tool("airhand_cancel", "Cancels a task of Airhand by its number from airhand_status.", new JsonObject { ["task"] = new JsonObject { ["type"] = "integer" } }, "task"),
    ];

    /// Answers one message. Null if it needs no answer.
    internal static async Task<JsonObject?> AnswerAsync(JsonObject ask, Func<string> who, Action<string> named, Func<Errand, CancellationToken, Task<string>> pass, CancellationToken stop)
    {
        var id = ask["id"]?.DeepClone();
        var method = ask["method"]?.GetValue<string>() ?? "";
        if (id is null) return null;
        JsonObject Good(JsonObject result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        JsonObject Bad(int code, string why) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = why } };
        switch (method)
        {
            case "initialize":
                named(ask["params"]?["clientInfo"]?["name"]?.ToString() ?? "");
                return Good(new() { ["protocolVersion"] = ask["params"]?["protocolVersion"]?.ToString() ?? "2025-06-18", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = Product.Name.ToLowerInvariant(), ["version"] = Product.Version } });
            case "ping": return Good([]);
            case "tools/list": return Good(new() { ["tools"] = Tools() });
            case "tools/call":
            {
                var args = ask["params"]?["arguments"] as JsonObject;
                Errand? errand = ask["params"]?["name"]?.ToString() switch
                {
                    "airhand_do" when args?["request"]?.ToString().Trim() is { Length: > 1 and <= 1000 } what => new(who(), what),
                    "airhand_status" => new(who(), null),
                    "airhand_cancel" when args?["task"]?.ToString() is { Length: > 0 } n => new(who(), null, n),
                    _ => null,
                };
                if (errand is null) return Bad(-32602, "Unknown tool, or its arguments are missing.");
                var said = await pass(errand, stop);
                return Good(new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = said }), ["isError"] = said.StartsWith("Error: ") });
            }
            default: return Bad(-32601, "Unknown method.");
        }
    }

    /// Runs until the other program closes its end.
    public static async Task SpeakAsync(Stream input, Stream output)
    {
        using var from = new StreamReader(input, new UTF8Encoding(false));
        using var to = new StreamWriter(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        using var end = new CancellationTokenSource();
        var writing = new SemaphoreSlim(1, 1);
        string name = "";
        var open = new List<Task>();
        while (await from.ReadLineAsync() is { } line)
        {
            if (line.Trim().Length == 0) continue;
            JsonObject? ask;
            try { ask = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { continue; }
            if (ask is null) continue;
            async Task Reply()
            {
                JsonObject? said;
                try { said = await AnswerAsync(ask, () => name, n => name = n.Length > 40 ? n[..40] : n, PassAsync, end.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception e) when (e is InvalidOperationException or FormatException) { return; }
                if (said is null) return;
                await writing.WaitAsync();
                try { await to.WriteLineAsync(said.ToJsonString()); } catch (IOException) { } finally { writing.Release(); }
            }
            // A task takes a while. Questions about it must still get through.
            var work = Reply();
            if (ask["method"]?.ToString() == "initialize") await work; else open.Add(work);
            open.RemoveAll(t => t.IsCompleted);
        }
        // Tasks end with the program that gave them. What is being written still goes out.
        await Task.WhenAny(Task.WhenAll(open), Task.Delay(300));
        end.Cancel();
    }
}
