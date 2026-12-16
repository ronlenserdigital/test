using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace HwidChecker;

public enum UpdateState { Disabled, Idle, Checking, UpToDate, Available, Downloading, Ready, Error }

/// <summary>
/// Automatic updates from GitHub Releases (AppInfo.UpdateRepo).
/// A release must contain HWIDChecker.exe and HWIDChecker.exe.sha256; an update is only installed if the
/// downloaded file's SHA-256 matches. Install = rename the running exe aside, put the new one in place, relaunch.
/// </summary>
public static class Updater
{
    public const string ExeAsset = "HWIDChecker.exe", ShaAsset = "HWIDChecker.exe.sha256";

    public static UpdateState State = UpdateState.Idle;
    public static string LatestVersion, Notes, Error, ReadyPath;
    public static int Percent;
    public static long Size;
    public static DateTime? LastCheck;
    public static event Action Changed;

    static string assetUrl, shaUrl;
    static readonly HttpClient http = MakeClient();
    static string Dir => Path.Combine(Store.Dir, "updates");
    static bool busy;

    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("HWIDChecker", AppInfo.Version));
        h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return h;
    }

    public static bool Enabled => AppInfo.UpdateRepo.Length > 0;
    internal static string ApiBase = "https://api.github.com"; // overridable for tests

    static void Set(UpdateState s) { State = s; Changed?.Invoke(); }

    public static int Compare(string a, string b)
    {
        static Version P(string v) => Version.TryParse((v ?? "0").TrimStart('v', 'V').Split('-', '+')[0], out var r) ? r : new Version(0, 0);
        return P(a).CompareTo(P(b));
    }

    /// <summary>Checks the latest release; optionally downloads it straight away.</summary>
    public static async Task CheckAsync(bool autoDownload)
    {
        if (!Enabled) { Set(UpdateState.Disabled); return; }
        if (busy || State is UpdateState.Downloading or UpdateState.Ready) return;
        busy = true;
        Set(UpdateState.Checking);
        try
        {
            var json = await http.GetStringAsync($"{ApiBase}/repos/{AppInfo.UpdateRepo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString();
            LastCheck = DateTime.Now;
            assetUrl = shaUrl = null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString();
                if (string.Equals(name, ExeAsset, StringComparison.OrdinalIgnoreCase)) { assetUrl = a.GetProperty("browser_download_url").GetString(); Size = a.GetProperty("size").GetInt64(); }
                if (string.Equals(name, ShaAsset, StringComparison.OrdinalIgnoreCase)) shaUrl = a.GetProperty("browser_download_url").GetString();
            }
            if (Compare(tag, AppInfo.Version) <= 0) { busy = false; Set(UpdateState.UpToDate); return; }
            LatestVersion = tag.TrimStart('v', 'V');
            Notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            if (assetUrl == null || shaUrl == null) { Error = "The new release is missing its download or checksum file."; busy = false; Set(UpdateState.Error); return; }
            var pending = PendingFor(LatestVersion);
            if (pending != null) { ReadyPath = pending; busy = false; Set(UpdateState.Ready); return; }
            busy = false;
            Set(UpdateState.Available);
            if (autoDownload) await DownloadAsync();
        }
        catch (Exception ex)
        {
            Error = ex is HttpRequestException hr && hr.StatusCode == System.Net.HttpStatusCode.NotFound ? "No releases published yet." : "Couldn't reach the update server.";
            busy = false;
            Set(UpdateState.Error);
        }
    }

    /// <summary>Downloads to %LOCALAPPDATA%\HWIDChecker\updates and verifies SHA-256 before marking it ready.</summary>
    public static async Task DownloadAsync()
    {
        if (busy || assetUrl == null || shaUrl == null) return;
        busy = true;
        Percent = 0;
        Set(UpdateState.Downloading);
        var tmp = Path.Combine(Dir, $"HWIDChecker-{LatestVersion}.download");
        try
        {
            Directory.CreateDirectory(Dir);
            var expected = (await http.GetStringAsync(shaUrl)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
            if (expected.Length != 64) throw new InvalidDataException("Bad checksum file");
            using (var resp = await http.GetAsync(assetUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? Size;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                var buf = new byte[81920]; long done = 0; int n, last = -1;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0) { Percent = (int)(done * 100 / total); if (Percent != last) { last = Percent; Changed?.Invoke(); } }
                }
            }
            var actual = await HashFile(tmp);
            if (actual != expected) { File.Delete(tmp); throw new InvalidDataException("Checksum mismatch"); }
            if (!IsExe(tmp)) { File.Delete(tmp); throw new InvalidDataException("Not a Windows executable"); }
            var final = Path.Combine(Dir, $"HWIDChecker-{LatestVersion}.exe");
            if (File.Exists(final)) File.Delete(final);
            File.Move(tmp, final);
            File.WriteAllText(final + ".sha256", expected);
            ReadyPath = final;
            busy = false;
            Set(UpdateState.Ready);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            Error = ex is InvalidDataException ? "The download failed verification and was discarded." : "The download didn't complete.";
            busy = false;
            Set(UpdateState.Error);
        }
    }

    /// <summary>Swaps in the verified update and relaunches. Returns false (with Error set) if it couldn't.</summary>
    public static bool ApplyAndRestart(string extraArgs = "")
    {
        try
        {
            if (ReadyPath == null || !File.Exists(ReadyPath)) return false;
            var expected = File.ReadAllText(ReadyPath + ".sha256").Trim();
            if (HashFile(ReadyPath).GetAwaiter().GetResult() != expected) { Error = "The downloaded update changed on disk and was discarded."; File.Delete(ReadyPath); return false; }
            var cur = Environment.ProcessPath;
            Swap(ReadyPath, cur);
            Process.Start(new ProcessStartInfo(cur, ("--updated " + extraArgs).Trim()) { UseShellExecute = false });
            try { File.Delete(ReadyPath); File.Delete(ReadyPath + ".sha256"); } catch { }
            return true;
        }
        catch (Exception ex)
        {
            Error = "Couldn't install the update: " + ex.GetType().Name;
            Changed?.Invoke();
            return false;
        }
    }

    /// <summary>Puts the new exe at <paramref name="cur"/>, keeping the old one as .old (rolled back on failure).</summary>
    internal static void Swap(string ready, string cur)
    {
        var old = cur + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(cur, old);                 // a running exe can be renamed, not overwritten
        try { File.Copy(ready, cur); }
        catch { File.Move(old, cur); throw; } // roll back
    }

    /// <summary>At launch: install an update that finished downloading last session. Returns true if the app is relaunching.</summary>
    public static bool ApplyPendingAtLaunch(string[] args)
    {
        try
        {
            if (!Directory.Exists(Dir)) return false;
            var best = Directory.GetFiles(Dir, "HWIDChecker-*.exe")
                .Select(f => (f, v: Path.GetFileNameWithoutExtension(f)["HWIDChecker-".Length..]))
                .Where(x => File.Exists(x.f + ".sha256") && Compare(x.v, AppInfo.Version) > 0)
                .OrderByDescending(x => Version.TryParse(x.v, out var v) ? v : new Version(0, 0)).FirstOrDefault();
            if (best.f == null) return false;
            ReadyPath = best.f;
            return ApplyAndRestart(args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) ? "--minimized" : "");
        }
        catch { return false; }
    }

    /// <summary>Removes the previous exe and stale downloads after a successful update.</summary>
    public static void Cleanup()
    {
        Task.Run(async () =>
        {
            var old = Environment.ProcessPath + ".old";
            for (int i = 0; i < 20 && File.Exists(old); i++)
            {
                try { File.Delete(old); } catch { await Task.Delay(500); }
            }
            try
            {
                if (Directory.Exists(Dir))
                    foreach (var f in Directory.GetFiles(Dir))
                    {
                        var name = Path.GetFileName(f);
                        if (name.EndsWith(".download") || (name.StartsWith("HWIDChecker-") && Compare(name["HWIDChecker-".Length..].Split(".exe")[0], AppInfo.Version) <= 0)) File.Delete(f);
                    }
            }
            catch { }
        });
    }

    static string PendingFor(string version)
    {
        var f = Path.Combine(Dir, $"HWIDChecker-{version}.exe");
        return File.Exists(f) && File.Exists(f + ".sha256") ? f : null;
    }

    static async Task<string> HashFile(string path)
    {
        await using var s = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(s)).ToLowerInvariant();
    }

    static bool IsExe(string path)
    {
        using var s = File.OpenRead(path);
        return s.ReadByte() == 'M' && s.ReadByte() == 'Z';
    }

    /// <summary>Very small Markdown-to-lines converter for release notes (headings, bullets, emphasis removed).</summary>
    public static List<(string text, bool heading, bool bullet)> ParseNotes(string md)
    {
        var list = new List<(string, bool, bool)>();
        foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.Length == 0) continue;
            bool h = l.StartsWith("#"), b = l.StartsWith("- ") || l.StartsWith("* ");
            l = l.TrimStart('#', '-', '*', ' ').Replace("**", "").Replace("__", "").Replace("`", "");
            if (l.Length > 0) list.Add((l, h, b));
        }
        return list;
    }
}
