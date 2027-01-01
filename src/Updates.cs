using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Airhand;

/// Asks GitHub for the number of the newest version. Sends nothing about the person and installs nothing.
static class Updates
{
    const string Ask = "https://api.github.com/repos/imridulagarwal/airhand/releases/latest";
    public const string Page = "https://github.com/imridulagarwal/airhand/releases/latest";


    /// "v1.10.0" is newer than "1.9.2".
    internal static bool IsNewer(string tag, string mine) => Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out var a) && Version.TryParse(mine, out var b) && a > b;

    /// What GitHub answered. Null for a draft or for something that isn't a version.
    internal static string? Read(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.TryGetProperty("tag_name", out var t) && !(d.RootElement.TryGetProperty("draft", out var x) && x.ValueKind == JsonValueKind.True) && t.GetString()?.TrimStart('v', 'V') is { } v && Version.TryParse(v, out _) ? v : null;
        }
        catch (JsonException) { return null; }
    }

    /// The newer version, if there is one, and whether GitHub answered at all.
    public static async Task<(string? Newer, bool Answered)> LookAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            // GitHub refuses requests without a name.
            http.DefaultRequestHeaders.UserAgent.ParseAdd(Product.Name);
            var said = Read(await http.GetStringAsync(Ask));
            return (said is not null && IsNewer(said, Product.Version) ? said : null, said is not null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return (null, false); }
    }

    public static void OpenPage() { try { using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Page) { UseShellExecute = true }); } catch (Exception) { } }
}
