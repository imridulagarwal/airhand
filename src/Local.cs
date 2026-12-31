using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Airhand;

/// Runs a model on this computer and asks it things. What it is asked for is in Brain.
sealed class LocalAi : IDisposable
{
    public const string Id = "local";

    static string? Program => Files.Find(@"local-ai\llama-server.exe", "llama", "llama-server.exe");
    public static bool Available => Program is not null;

    readonly HttpClient http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    readonly SemaphoreSlim starting = new(1, 1);
    Process? server;
    int port;
    System.Threading.Timer? idle;
    LocalModel? model, running;

    public event Action<string>? Status;

    /// Takes effect at the next request.
    public LocalModel? Model { get => model; set => model = value; }
    public bool Ready => model is not null && Available;
    public bool Sees => model?.Eyes is not null;
    /// How fast it wrote last time, in tokens a second.
    public double Speed { get; private set; }

    public async Task WarmAsync(CancellationToken stop = default)
    {
        await starting.WaitAsync(stop);
        try
        {
            // It holds gigabytes, so it leaves after twenty quiet minutes.
            idle?.Dispose();
            idle = new System.Threading.Timer(_ => { if (busy == 0) Quit(); }, null, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(1));
            if (server is { HasExited: false } && running == model) return;
            if (Program is not { } program) throw new StepFailed($"The local AI program is missing. Install {Product.Name} again.");
            if (model is not { } m || !File.Exists(m.File)) throw new StepFailed("No local model is chosen. Open Models in the settings and pick one.");
            if (server is { HasExited: false }) Quit();
            Status?.Invoke("Waking up the local AI…");
            using var time = Track.Start("model", m.Name);
            time.Note = "loading";
            var clock = Stopwatch.StartNew();
            using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
            var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(program)! };
            // A laptop's own graphics chip helps small models. It slows big ones down, and it can't hold them.
            bool graphics = m.Bytes < 3_500_000_000;
            foreach (var a in new[] { "-m", m.File, "--host", "127.0.0.1", "--port", port.ToString(), "-ngl", graphics ? "99" : "0", "-c", "24576", "-np", "3", "--no-webui", "--jinja", "--no-warmup", "-fit", "off" }) info.ArgumentList.Add(a);
            if (m.Eyes is { } eyes) { foreach (var a in new[] { "--mmproj", eyes, "--image-max-tokens", "720" }) info.ArgumentList.Add(a); } // finer pictures take several seconds more
            try { server = Process.Start(info); }
            catch (Exception) { throw new StepFailed("Windows didn't let the local AI start. Security software may be blocking it."); }
            Children.Add(server!);
            running = m;
            for (int i = 0; i < 600; i++)
            {
                if (server!.HasExited) throw new StepFailed($"{m.Name} doesn't start. There may be too little free memory, or this model needs a newer version of {Product.Name}. Pick another one in Models.");
                try { using var r = await http.GetAsync($"http://127.0.0.1:{port}/health", stop); if (r.IsSuccessStatusCode) { Diary.Note($"   loaded {m.Name} in {clock.Elapsed.TotalSeconds:0.0} s"); _ = PrimeAsync(); return; } }
                catch (HttpRequestException) { }
                await Task.Delay(200, stop);
            }
            Quit();
            throw new StepFailed("The local AI didn't start in time.");
        }
        finally { starting.Release(); }
    }

    int busy;
    /// Reading ahead for later. A request that is here now goes first.
    CancellationTokenSource? extra;

    /// Reads the long instructions once while the person is still talking or typing. Later requests start from there.
    async Task PrimeAsync()
    {
        Interlocked.Increment(ref busy);
        var mine = extra = new CancellationTokenSource();
        try
        {
            using (await PostAsync(Body(Brain.Sorting, "Request: ", 1, null, null, false), CancellationToken.None)) { }
            using (await PostAsync(Body(Brain.Acting, "Request: ", 1, null, null, false), mine.Token)) { }
        }
        catch (Exception) { }
        finally { Interlocked.Decrement(ref busy); }
    }

    object Body(string system, string user, int most, string? picture, object? schema, bool stream) => new
    {
        // Sorting has a place of its own, so a new request is understood while another task is being written.
        id_slot = system == Brain.Sorting ? 0 : system == Brain.Acting ? 2 : 1,
        temperature = 0.0, max_tokens = most, stream, cache_prompt = true,
        // Thinking first would take minutes on a laptop.
        chat_template_kwargs = new { enable_thinking = false, reasoning_effort = "low" },
        response_format = schema is null ? null : new { type = "json_schema", json_schema = new { name = "answer", strict = true, schema } },
        messages = new object[]
        {
            new { role = "system", content = system },
            new { role = "user", content = picture is null ? user : (object)new object[] { new { type = "image_url", image_url = new { url = picture } }, new { type = "text", text = user } } },
        },
    };

    async Task<HttpResponseMessage> PostAsync(object body, CancellationToken stop)
    {
        var json = JsonSerializer.Serialize(body, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        using var ask = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/v1/chat/completions") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        try
        {
            var r = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
            if (r.IsSuccessStatusCode) return r;
            r.Dispose();
        }
        catch (HttpRequestException) { }
        throw new StepFailed("The local AI couldn't answer. Try again, or pick another model in Models.");
    }

    /// Every answer ends with how long it took.
    void Timed(JsonElement answer, Track.Span time)
    {
        if (!answer.TryGetProperty("timings", out var t) || t.ValueKind != JsonValueKind.Object) return;
        double Get(string name) => t.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        Speed = Get("predicted_per_second");
        LastRead = (int)Get("prompt_n");
        (time.Read, time.ReadSeconds, time.Wrote, time.WroteSeconds) = (LastRead, Math.Round(Get("prompt_ms") / 1000, 2), (int)Get("predicted_n"), Math.Round(Get("predicted_ms") / 1000, 2));
        Diary.Note($"   {running?.Name}: read {LastRead} tokens in {Get("prompt_ms") / 1000:0.0} s, wrote {Get("predicted_n"):0} in {Get("predicted_ms") / 1000:0.0} s");
    }

    /// How much was new to it last time, in tokens.
    public int LastRead { get; private set; }

    /// An answer in a fixed form. The form limits what the model can write, so even a small one can't go astray.
    public async Task<JsonElement> FormAsync(string system, string user, object schema, int most, CancellationToken stop, string? picture = null)
    {
        await WarmAsync(stop);
        Interlocked.Increment(ref busy);
        using var time = Track.Start("model", running?.Name ?? "", system == Brain.Sorting ? "understand" : system == Brain.Acting ? "decide" : "write");
        try
        {
            if (system != Brain.Acting) extra?.Cancel();
            using var r = await PostAsync(Body(system, user, most, picture, schema, false), stop);
            using var all = JsonDocument.Parse(await r.Content.ReadAsStringAsync(stop));
            Timed(all.RootElement, time);
            using var said = JsonDocument.Parse(all.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "");
            return said.RootElement.Clone();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { throw new StepFailed("The local AI gave an answer I can't use. Say it in other words."); }
        finally { Interlocked.Decrement(ref busy); }
    }

    /// Free text, handed on piece by piece while it is written.
    public async Task<string> WriteAsync(string system, string user, int most, Action<string>? piece, CancellationToken stop, string? picture = null)
    {
        await WarmAsync(stop);
        Interlocked.Increment(ref busy);
        using var time = Track.Start("model", running?.Name ?? "", "write");
        try
        {
            extra?.Cancel();
            using var r = await PostAsync(Body(system, user, most, picture, null, true), stop);
            using var from = new StreamReader(await r.Content.ReadAsStreamAsync(stop), Encoding.UTF8);
            var all = new StringBuilder();
            while (await from.ReadLineAsync(stop) is { } line)
            {
                if (!line.StartsWith("data: ") || line == "data: [DONE]") continue;
                using var d = JsonDocument.Parse(line[6..]);
                Timed(d.RootElement, time);
                if (!d.RootElement.TryGetProperty("choices", out var c) || c.GetArrayLength() == 0) continue;
                if (c[0].GetProperty("delta").TryGetProperty("content", out var x) && x.GetString() is { Length: > 0 } text) { all.Append(text); piece?.Invoke(text); }
            }
            return all.ToString();
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException) { throw new StepFailed("The local AI stopped while it was writing. Try again."); }
        finally { Interlocked.Decrement(ref busy); }
    }

    void Quit()
    {
        try { server?.Kill(); } catch (Exception) { }
        server?.Dispose();
        server = null;
        running = null;
    }

    public void Dispose() { idle?.Dispose(); Quit(); http.Dispose(); }
}

/// Finds a program or model beside the installed app, or in the tools folder while developing.
static class Files
{
    public static string? Find(string installed, params string[] source)
    {
        var here = Path.Combine(AppContext.BaseDirectory, installed);
        if (File.Exists(here)) return here;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Path.Combine([d.FullName, "tools", .. source]) is var f && File.Exists(f)) return f;
        return null;
    }
}
