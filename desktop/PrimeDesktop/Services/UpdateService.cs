using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace PrimeDesktop.Services;

public class AppUpdateInfo
{
    public string TagName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public bool IsPatch { get; set; }
}

public static class UpdateService
{
    private const string ReleasesApiUrl = "https://api.github.com/repos/Vaniahorosh/Prime_messenger_Desktop/releases?per_page=10";

    private static readonly string[] MirrorPrefixes =
    {
        "",
        "https://gh-proxy.com/",
        "https://ghproxy.net/",
        "https://mirror.ghproxy.com/",
        "https://ghfast.top/"
    };

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PrimeDesktop-Updater/0.4");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        return ver ?? new Version(0, 4, 0, 0);
    }

    public static async Task<AppUpdateInfo?> CheckForUpdatesAsync()
    {
        string? json = null;
        foreach (string prefix in MirrorPrefixes)
        {
            string url = string.IsNullOrEmpty(prefix) ? ReleasesApiUrl : $"{prefix}{ReleasesApiUrl}";
            try
            {
                using var resp = await Http.GetAsync(url);
                if (!resp.IsSuccessStatusCode) continue;

                string body = await resp.Content.ReadAsStringAsync();
                if (!string.IsNullOrWhiteSpace(body) && body.TrimStart().StartsWith("["))
                {
                    json = body;
                    App.Log($"[Update] Fetched releases via '{(string.IsNullOrEmpty(prefix) ? "github.com" : prefix)}'");
                    break;
                }
            }
            catch (Exception ex)
            {
                App.Log($"[Update] Endpoint '{url}' failed: {ex.Message}");
            }
        }

        if (string.IsNullOrEmpty(json))
        {
            return await CheckLatestViaWebRedirectAsync();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var current = GetCurrentVersion();
            AppUpdateInfo? best = null;
            (int major, int minor, int build, int patch) bestTuple = (current.Major, current.Minor, Math.Max(0, current.Build), 0);

            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                if (rel.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean()) continue;

                string tag = rel.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? "") : "";
                var parsed = ParseVersionTuple(tag);
                if (parsed == null) continue;

                if (CompareTuples(parsed.Value, bestTuple) > 0)
                {
                    string? assetUrl = null;
                    string assetName = "PrimeDesktop.exe";

                    if (rel.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var asset in assets.EnumerateArray())
                        {
                            string name = asset.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                            string dl = asset.TryGetProperty("browser_download_url", out var uProp) ? (uProp.GetString() ?? "") : "";
                            if (name.Equals("PrimeDesktop.exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                            {
                                assetUrl = dl;
                                assetName = name;
                                break;
                            }
                        }

                        if (string.IsNullOrEmpty(assetUrl))
                        {
                            foreach (var asset in assets.EnumerateArray())
                            {
                                string name = asset.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                                string dl = asset.TryGetProperty("browser_download_url", out var uProp) ? (uProp.GetString() ?? "") : "";
                                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                                {
                                    assetUrl = dl;
                                    assetName = name;
                                    break;
                                }
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(assetUrl)) continue;

                    bestTuple = parsed.Value;
                    best = new AppUpdateInfo
                    {
                        TagName = tag,
                        Title = rel.TryGetProperty("name", out var nameProp) ? (nameProp.GetString() ?? tag) : tag,
                        ReleaseNotes = rel.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? "") : "",
                        DownloadUrl = assetUrl,
                        AssetName = assetName,
                        IsPatch = tag.Contains("patch", StringComparison.OrdinalIgnoreCase) || parsed.Value.patch > 0
                    };
                }
            }

            return best;
        }
        catch (Exception ex)
        {
            App.Log($"[Update] Parse error: {ex.Message}");
            return null;
        }
    }

    private static async Task<AppUpdateInfo?> CheckLatestViaWebRedirectAsync()
    {
        const string latestWeb = "https://github.com/Vaniahorosh/Prime_messenger_Desktop/releases/latest";
        using var noRedirectHandler = new HttpClientHandler { AllowAutoRedirect = false };
        using var webClient = new HttpClient(noRedirectHandler) { Timeout = TimeSpan.FromSeconds(8) };
        webClient.DefaultRequestHeaders.UserAgent.ParseAdd("PrimeDesktop-Updater/0.4");

        foreach (string prefix in MirrorPrefixes)
        {
            string url = string.IsNullOrEmpty(prefix) ? latestWeb : $"{prefix}{latestWeb}";
            try
            {
                using var resp = await webClient.GetAsync(url);
                string? loc = resp.Headers.Location?.ToString();
                if (string.IsNullOrEmpty(loc)) continue;

                int tagIdx = loc.LastIndexOf("/tag/", StringComparison.OrdinalIgnoreCase);
                if (tagIdx < 0) continue;
                string tag = loc.Substring(tagIdx + 5).Trim('/');
                var parsed = ParseVersionTuple(tag);
                if (parsed == null) continue;

                var current = GetCurrentVersion();
                var curTuple = (current.Major, current.Minor, Math.Max(0, current.Build), 0);
                if (CompareTuples(parsed.Value, curTuple) > 0)
                {
                    return new AppUpdateInfo
                    {
                        TagName = tag,
                        Title = $"Prime Desktop {tag}",
                        DownloadUrl = $"https://github.com/Vaniahorosh/Prime_messenger_Desktop/releases/download/{tag}/PrimeDesktop.exe",
                        AssetName = "PrimeDesktop.exe",
                        IsPatch = tag.Contains("patch", StringComparison.OrdinalIgnoreCase) || parsed.Value.patch > 0
                    };
                }
                return null;
            }
            catch { }
        }
        return null;
    }

    public static async Task<string?> DownloadUpdateAsync(
        AppUpdateInfo update,
        IProgress<double>? progress = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl)) return null;

        string updateDir = Path.Combine(Path.GetTempPath(), "PrimeDesktop", "Update");
        Directory.CreateDirectory(updateDir);
        string destPath = Path.Combine(updateDir, update.AssetName);

        using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("PrimeDesktop-Updater/0.4");

        foreach (string prefix in MirrorPrefixes)
        {
            string url = string.IsNullOrEmpty(prefix) ? update.DownloadUrl : $"{prefix}{update.DownloadUrl}";
            try
            {
                using var resp = await dlClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (!resp.IsSuccessStatusCode) continue;

                long total = resp.Content.Headers.ContentLength ?? -1;
                await using var netStream = await resp.Content.ReadAsStreamAsync(cancellationToken);
                await using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 32768, true))
                {
                    byte[] buffer = new byte[32768];
                    long readTotal = 0;
                    int read;
                    while ((read = await netStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                    {
                        await fs.WriteAsync(buffer, 0, read, cancellationToken);
                        readTotal += read;
                        if (total > 0)
                        {
                            progress?.Report(Math.Min(100.0, (double)readTotal / total * 100.0));
                        }
                    }
                }

                // Verify PE header ('MZ') and minimum size (> 1 MB) to guard against HTML mirror error pages
                var fi = new FileInfo(destPath);
                if (fi.Exists && fi.Length > 1_000_000)
                {
                    byte[] magic = new byte[2];
                    await using var checkStream = File.OpenRead(destPath);
                    if (await checkStream.ReadAsync(magic, 0, 2, cancellationToken) == 2 && magic[0] == (byte)'M' && magic[1] == (byte)'Z')
                    {
                        progress?.Report(100.0);
                        App.Log($"[Update] Downloaded valid executable ({fi.Length} bytes) from '{(string.IsNullOrEmpty(prefix) ? "github.com" : prefix)}'");
                        return destPath;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                App.Log($"[Update] Download failed from '{url}': {ex.Message}");
            }
        }

        return null;
    }

    public static bool LaunchSelfUpdateAndRestart(string downloadedExePath)
    {
        try
        {
            string? currentExe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(currentExe) || !File.Exists(downloadedExePath)) return false;

            int pid = Environment.ProcessId;
            string scriptPath = Path.Combine(Path.GetTempPath(), "PrimeDesktop", "Update", "apply_update.cmd");
            string backupPath = currentExe + ".bak";

            string script = $@"@echo off
setlocal
set ""PID={pid}""
set ""SRC={downloadedExePath}""
set ""DST={currentExe}""
set ""BAK={backupPath}""

:WAIT_LOOP
tasklist /FI ""PID eq %PID%"" 2>nul | find ""%PID%"" >nul
if not errorlevel 1 (
    ping -n 2 127.0.0.1 >nul
    goto :WAIT_LOOP
)

if exist ""%DST%"" copy /y ""%DST%"" ""%BAK%"" >nul 2>nul
copy /y ""%SRC%"" ""%DST%"" >nul
if errorlevel 1 (
    if exist ""%BAK%"" copy /y ""%BAK%"" ""%DST%"" >nul 2>nul
) else (
    del /f /q ""%BAK%"" >nul 2>nul
    del /f /q ""%SRC%"" >nul 2>nul
)

start """" ""%DST%""
del /f /q ""%~f0"" >nul 2>nul
";
            File.WriteAllText(scriptPath, script, System.Text.Encoding.Default);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false
            });

            return true;
        }
        catch (Exception ex)
        {
            App.Log($"[Update] LaunchSelfUpdateAndRestart failed: {ex.Message}");
            return false;
        }
    }

    private static (int major, int minor, int build, int patch)? ParseVersionTuple(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var m = Regex.Match(tag, @"(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return null;

        int major = int.Parse(m.Groups[1].Value);
        int minor = int.Parse(m.Groups[2].Value);
        int build = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;

        int patch = 0;
        var pm = Regex.Match(tag, @"(?:patch|p|hotfix)[-_.]?(\d+)", RegexOptions.IgnoreCase);
        if (pm.Success) patch = int.Parse(pm.Groups[1].Value);

        return (major, minor, build, patch);
    }

    private static int CompareTuples((int major, int minor, int build, int patch) a, (int major, int minor, int build, int patch) b)
    {
        if (a.major != b.major) return a.major.CompareTo(b.major);
        if (a.minor != b.minor) return a.minor.CompareTo(b.minor);
        if (a.build != b.build) return a.build.CompareTo(b.build);
        return a.patch.CompareTo(b.patch);
    }
}
