using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class GitHubReleaseService
{
    private static readonly HttpClient HttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ZapretAU-Updater", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.v3+json"));
        return client;
    }

    public async Task<GitHubReleaseInfo> GetLatestReleaseAsync(
        string repoOwner = "Flowseal",
        string repoName = "zapret-discord-youtube",
        CancellationToken cancellationToken = default)
    {
        var url = $"https://api.github.com/repos/{repoOwner}/{repoName}/releases/latest";

        using var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
        {
            var resetTimeDesc = string.Empty;
            if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resetValues))
            {
                var resetRaw = resetValues.FirstOrDefault();
                if (long.TryParse(resetRaw, out var unixSeconds))
                {
                    var resetDate = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
                    resetTimeDesc = $" Лимит сбросится в {resetDate:HH:mm:ss}.";
                }
            }
            throw new InvalidOperationException($"Превышен лимит запросов GitHub API (Rate Limit).{resetTimeDesc}");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Ошибка получения релиза с GitHub: HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        using var jsonStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = doc.RootElement;

        var tagName = root.GetProperty("tag_name").GetString() ?? string.Empty;
        var name = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? tagName : tagName;
        var body = root.TryGetProperty("body", out var bodyProp) ? bodyProp.GetString() ?? string.Empty : string.Empty;
        var htmlUrl = root.TryGetProperty("html_url", out var htmlProp) ? htmlProp.GetString() : null;
        var isPrerelease = root.TryGetProperty("prerelease", out var preProp) && preProp.GetBoolean();
        var isDraft = root.TryGetProperty("draft", out var draftProp) && draftProp.GetBoolean();

        DateTime? publishedAt = null;
        if (root.TryGetProperty("published_at", out var pubProp) && pubProp.GetString() is string pubStr)
        {
            if (DateTime.TryParse(pubStr, out var dt)) publishedAt = dt;
        }

        var releaseInfo = new GitHubReleaseInfo
        {
            TagName = tagName,
            NormalizedVersion = VersionComparer.NormalizeVersion(tagName),
            Name = name,
            Body = body,
            HtmlUrl = htmlUrl,
            IsPrerelease = isPrerelease,
            IsDraft = isDraft,
            PublishedAt = publishedAt
        };

        // Find .zip asset
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var assetName = asset.GetProperty("name").GetString() ?? string.Empty;
                var downloadUrl = asset.GetProperty("browser_download_url").GetString();
                var size = asset.TryGetProperty("size", out var sizeProp) ? sizeProp.GetInt64() : 0;

                if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    releaseInfo.ZipAssetName = assetName;
                    releaseInfo.ZipAssetUrl = downloadUrl;
                    releaseInfo.ZipAssetSize = size;
                    break;
                }
            }
        }

        // Check body for SHA-256
        releaseInfo.ExpectedSha256 = TryExtractSha256(body);

        return releaseInfo;
    }

    public async Task DownloadReleaseArchiveAsync(
        string downloadUrl,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var destDir = Path.GetDirectoryName(destinationPath);
        if (destDir != null) Directory.CreateDirectory(destDir);

        var tempPath = destinationPath + ".part";

        try
        {
            using var response = await HttpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;

            using (var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, cancellationToken).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (totalBytes > 0 && progress != null)
                    {
                        var percentage = (double)totalRead / totalBytes;
                        progress.Report(percentage);
                    }
                }
            }

            if (File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }

            File.Move(tempPath, destinationPath);
            progress?.Report(1.0);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    public ArchiveVerificationResult VerifyReleaseArchive(
        string zipFilePath,
        string? expectedSha256 = null,
        bool allowStructureMismatch = false)
    {
        var result = new ArchiveVerificationResult();

        if (!File.Exists(zipFilePath))
        {
            result.ErrorMessage = "Файл архива не существует";
            return result;
        }

        var fi = new FileInfo(zipFilePath);
        if (fi.Length == 0)
        {
            result.ErrorMessage = "Файл архива пустой (0 байт)";
            return result;
        }

        result.Sha256 = HashHelper.ComputeFileSha256(zipFilePath);

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            result.HasExpectedChecksum = true;
            result.ChecksumMatches = string.Equals(result.Sha256, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
            if (!result.ChecksumMatches)
            {
                result.ErrorMessage = $"Контрольная сумма SHA-256 не совпадает (ожидалось: {expectedSha256}, получено: {result.Sha256})";
                return result;
            }
        }

        try
        {
            using var archive = ZipFile.OpenRead(zipFilePath);
            result.EntryCount = archive.Entries.Count;

            if (result.EntryCount == 0)
            {
                result.ErrorMessage = "Архив повреждён или не содержит файлов";
                return result;
            }

            // Zip Slip validation
            foreach (var entry in archive.Entries)
            {
                var norm = entry.FullName.Replace('\\', '/');
                if (norm.Contains("../") || norm.Contains("..\\") || norm.StartsWith("/") || norm.StartsWith("\\"))
                {
                    result.ErrorMessage = $"Обнаружен небезопасный путь в архиве (Zip Slip): {entry.FullName}";
                    return result;
                }
            }

            // Determine if archive has a top-level folder prefix
            string rootPrefix = string.Empty;
            var winwsEntry = archive.Entries.FirstOrDefault(e =>
            {
                var norm = e.FullName.Replace('\\', '/');
                return norm.EndsWith("bin/winws2.exe", StringComparison.OrdinalIgnoreCase)
                    || norm.EndsWith("bin/winws.exe", StringComparison.OrdinalIgnoreCase);
            });

            if (winwsEntry != null)
            {
                var norm = winwsEntry.FullName.Replace('\\', '/');
                var binIndex = norm.IndexOf("bin/winws2.exe", StringComparison.OrdinalIgnoreCase);
                if (binIndex < 0)
                {
                    binIndex = norm.IndexOf("bin/winws.exe", StringComparison.OrdinalIgnoreCase);
                }
                if (binIndex > 0)
                {
                    rootPrefix = norm.Substring(0, binIndex);
                }
                result.HasWinws = true;
            }
            else
            {
                // Fallback: try to detect rootPrefix via service.bat or single top-level directory
                var anyServiceBat = archive.Entries.FirstOrDefault(e =>
                {
                    var norm = e.FullName.Replace('\\', '/');
                    return norm.Equals("service.bat", StringComparison.OrdinalIgnoreCase)
                        || norm.EndsWith("/service.bat", StringComparison.OrdinalIgnoreCase);
                });

                if (anyServiceBat != null)
                {
                    var norm = anyServiceBat.FullName.Replace('\\', '/');
                    var idx = norm.LastIndexOf("service.bat", StringComparison.OrdinalIgnoreCase);
                    if (idx > 0) rootPrefix = norm.Substring(0, idx);
                }
                else
                {
                    rootPrefix = DetectCommonRootPrefix(archive.Entries);
                }
            }

            result.RootPrefix = rootPrefix;

            var serviceBatEntry = archive.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName.Replace('\\', '/'), $"{rootPrefix}service.bat", StringComparison.OrdinalIgnoreCase));
            result.HasServiceBat = serviceBatEntry != null;

            var listsFolderEntry = archive.Entries.Any(e =>
                e.FullName.Replace('\\', '/').StartsWith($"{rootPrefix}lists/", StringComparison.OrdinalIgnoreCase));
            result.HasLists = listsFolderEntry;

            if (!result.HasWinws || !result.HasServiceBat || !result.HasLists)
            {
                result.IsStructureMismatch = true;
                if (allowStructureMismatch)
                {
                    result.IsValid = true;
                    return result;
                }

                result.ErrorMessage = $"Архив не содержит обязательных файлов Flowseal Zapret (winws: {result.HasWinws}, service.bat: {result.HasServiceBat}, lists: {result.HasLists})";
                return result;
            }

            result.IsValid = true;
            return result;
        }
        catch (InvalidDataException ex)
        {
            result.ErrorMessage = $"Архив поврежден: {ex.Message}";
            return result;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Ошибка проверки архива: {ex.Message}";
            return result;
        }
    }

    private static string DetectCommonRootPrefix(System.Collections.ObjectModel.ReadOnlyCollection<ZipArchiveEntry> entries)
    {
        string? firstTopDir = null;
        foreach (var entry in entries)
        {
            var norm = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(norm)) continue;

            var slashIdx = norm.IndexOf('/');
            if (slashIdx <= 0)
            {
                // Has top-level file without directory prefix
                return string.Empty;
            }

            var topDir = norm.Substring(0, slashIdx + 1);
            if (firstTopDir == null)
            {
                firstTopDir = topDir;
            }
            else if (!string.Equals(firstTopDir, topDir, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
        }

        return firstTopDir ?? string.Empty;
    }

    private static string? TryExtractSha256(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var match = Regex.Match(text, @"\b([a-fA-F0-9]{64})\b");
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }
}
