using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using ZapretAU.Core.Utils;

namespace ZapretAU.Windows.Services;

public class SelfUpdateCheckResult
{
    public bool IsUpdateAvailable { get; set; }
    public string CurrentVersion { get; set; } = string.Empty;
    public string LatestVersion { get; set; } = string.Empty;
    public string? AssetUrl { get; set; }
    public string? AssetName { get; set; }
    public long AssetSize { get; set; }
    public string? ReleaseNotes { get; set; }
    public string? ErrorMessage { get; set; }
}

[SupportedOSPlatform("windows")]
public class SelfUpdateService
{
    private const string RepoOwner = "Stainty";
    private const string RepoName = "Zapret-AU";

    private static readonly HttpClient HttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ZapretAU-SelfUpdater", "2.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.v3+json"));
        return client;
    }

    public static string GetCurrentVersion()
    {
        var ver = Assembly.GetEntryAssembly()?.GetName().Version;
        if (ver == null) return "2.0.0";
        return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static string? GetTargetLauncherPath()
    {
        var launcherPath = Environment.GetEnvironmentVariable("ZAPRET_AU_LAUNCHER_PATH");
        if (!string.IsNullOrWhiteSpace(launcherPath) && File.Exists(launcherPath))
        {
            return launcherPath;
        }

        return Environment.ProcessPath;
    }

    public async Task<SelfUpdateCheckResult> CheckForSelfUpdateAsync(bool isLite, CancellationToken cancellationToken = default)
    {
        var currentVer = GetCurrentVersion();
        var result = new SelfUpdateCheckResult
        {
            CurrentVersion = currentVer
        };

        try
        {
            var url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
            using var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return result;
            }

            if (!response.IsSuccessStatusCode)
            {
                result.ErrorMessage = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}";
                return result;
            }

            using var jsonStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tagName = root.GetProperty("tag_name").GetString() ?? string.Empty;
            var body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;
            var latestVer = VersionComparer.NormalizeVersion(tagName);

            result.LatestVersion = latestVer;
            result.ReleaseNotes = body;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                string? fallbackUrl = null;
                string? fallbackName = null;
                long fallbackSize = 0;

                var expectedExact = isLite ? "Zapret-AU-Lite.exe" : "Zapret-AU.exe";

                foreach (var asset in assets.EnumerateArray())
                {
                    var assetName = asset.GetProperty("name").GetString() ?? string.Empty;
                    var downloadUrl = asset.GetProperty("browser_download_url").GetString();
                    var size = asset.TryGetProperty("size", out var sizeProp) ? sizeProp.GetInt64() : 0;

                    if (!assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.Equals(assetName, expectedExact, StringComparison.OrdinalIgnoreCase))
                    {
                        result.AssetName = assetName;
                        result.AssetUrl = downloadUrl;
                        result.AssetSize = size;
                        break;
                    }

                    bool isLiteAsset = assetName.Contains("Lite", StringComparison.OrdinalIgnoreCase);
                    if (isLite == isLiteAsset && fallbackUrl == null)
                    {
                        fallbackName = assetName;
                        fallbackUrl = downloadUrl;
                        fallbackSize = size;
                    }
                }

                if (string.IsNullOrEmpty(result.AssetUrl) && !string.IsNullOrEmpty(fallbackUrl))
                {
                    result.AssetName = fallbackName;
                    result.AssetUrl = fallbackUrl;
                    result.AssetSize = fallbackSize;
                }
            }

            if (!string.IsNullOrEmpty(result.AssetUrl) && VersionComparer.IsNewer(latestVer, currentVer))
            {
                result.IsUpdateAvailable = true;
            }

            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = ex.Message;
            return result;
        }
    }

    public async Task<(bool Success, string? ErrorMessage)> DownloadAndApplySelfUpdateAsync(
        SelfUpdateCheckResult release,
        bool restartMinimized = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(release.AssetUrl))
        {
            return (false, "В релизе не найден подходящий .exe файл.");
        }

        var targetExePath = GetTargetLauncherPath();
        if (string.IsNullOrEmpty(targetExePath))
        {
            return (false, "Не удалось определить путь к текущему исполняемому файлу.");
        }

        var updateDir = Path.Combine(Path.GetTempPath(), "ZapretAU", "SelfUpdate");
        Directory.CreateDirectory(updateDir);

        var fileName = string.IsNullOrWhiteSpace(release.AssetName) ? "Zapret-AU-Update.exe" : release.AssetName;
        var tempNewExe = Path.Combine(updateDir, fileName + ".new");

        try
        {
            using (var response = await HttpClient.GetAsync(release.AssetUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var fs = new FileStream(tempNewExe, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                await contentStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);
            }

            var fi = new FileInfo(tempNewExe);
            if (!fi.Exists || fi.Length < 65536)
            {
                return (false, "Скачанный файл обновления повреждён или слишком мал.");
            }

            // Validate PE header ('MZ')
            using (var fs = File.OpenRead(tempNewExe))
            {
                if (fs.ReadByte() != 0x4D || fs.ReadByte() != 0x5A)
                {
                    return (false, "Скачанный файл не является корректным исполняемым файлом Windows.");
                }
            }

            var currentPid = Process.GetCurrentProcess().Id;
            var scriptPath = Path.Combine(updateDir, "apply_self_update.ps1");
            var restartArgs = restartMinimized ? " -ArgumentList '--minimized'" : "";

            var escapedSource = tempNewExe.Replace("'", "''");
            var escapedTarget = targetExePath.Replace("'", "''");
            var escapedScript = scriptPath.Replace("'", "''");

            var scriptContent = $@"
$ErrorActionPreference = 'SilentlyContinue'
try {{
    Wait-Process -Id {currentPid} -Timeout 10
}} catch {{}}
Start-Sleep -Milliseconds 300

$copied = $false
for ($i = 0; $i -lt 15; $i++) {{
    try {{
        Copy-Item -LiteralPath '{escapedSource}' -Destination '{escapedTarget}' -Force -ErrorAction Stop
        $copied = $true
        break
    }} catch {{
        Start-Sleep -Milliseconds 300
    }}
}}

if ($copied) {{
    Remove-Item -LiteralPath '{escapedSource}' -Force
    Start-Process -FilePath '{escapedTarget}'{restartArgs}
}}
Remove-Item -LiteralPath '{escapedScript}' -Force
";
            File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(true));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process.Start(psi);
            return (true, null);
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(tempNewExe)) File.Delete(tempNewExe);
            }
            catch { }
            return (false, ex.Message);
        }
    }
}
