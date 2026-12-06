using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net.Http;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ZapretAU.Core.Models;

namespace ZapretAU.Windows.Services;

[SupportedOSPlatform("windows")]
public class FlowsealControlService
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    #region 1. Game Filter (utils\game_filter.enabled)

    public GameFilterSettings GetGameFilterSettings(string zapretPath)
    {
        var settings = new GameFilterSettings();
        var flagFile = Path.Combine(zapretPath, "utils", "game_filter.enabled");
        if (!File.Exists(flagFile))
        {
            return settings;
        }

        try
        {
            var lines = File.ReadAllLines(flagFile);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || line.StartsWith(';'))
                    continue;

                var eqIdx = line.IndexOf('=');
                if (eqIdx <= 0) continue;

                var key = line[..eqIdx].Trim().ToLowerInvariant();
                var val = line[(eqIdx + 1)..].Trim();

                switch (key)
                {
                    case "mode":
                        settings.Mode = val.ToLowerInvariant();
                        break;
                    case "tcp":
                        if (!string.IsNullOrWhiteSpace(val)) settings.TcpRange = val;
                        break;
                    case "udp":
                        if (!string.IsNullOrWhiteSpace(val)) settings.UdpRange = val;
                        break;
                }
            }
        }
        catch
        {
            // fallback defaults
        }

        return settings;
    }

    public void SaveGameFilterSettings(string zapretPath, GameFilterSettings settings)
    {
        var utilsDir = Path.Combine(zapretPath, "utils");
        Directory.CreateDirectory(utilsDir);
        var flagFile = Path.Combine(utilsDir, "game_filter.enabled");

        var content = new StringBuilder();
        content.AppendLine($"mode={settings.Mode.ToLowerInvariant()}");
        content.AppendLine($"tcp={settings.TcpRange}");
        content.AppendLine($"udp={settings.UdpRange}");

        File.WriteAllText(flagFile, content.ToString(), new UTF8Encoding(false));
    }

    #endregion

    #region 2. Active Fakes Replacement (bin\ACTIVE_*.bin)

    public List<FakeFileInfo> GetAvailableFakes(string zapretPath, out string currentDiscordFake, out string currentGameFake)
    {
        currentDiscordFake = "(не найден)";
        currentGameFake = "(не найден)";

        var fakes = new List<FakeFileInfo>();
        var binPath = Path.Combine(zapretPath, "bin");
        if (!Directory.Exists(binPath))
            return fakes;

        string? discordHash = null;
        string? gameHash = null;

        var discordActiveFile = Path.Combine(binPath, "ACTIVE_DISCORD_UDP.bin");
        if (File.Exists(discordActiveFile))
        {
            discordHash = ComputeSha256(discordActiveFile);
        }

        var gameActiveFile = Path.Combine(binPath, "ACTIVE_GAME_UDP.bin");
        if (File.Exists(gameActiveFile))
        {
            gameHash = ComputeSha256(gameActiveFile);
        }

        var binFiles = Directory.GetFiles(binPath, "*.bin");
        foreach (var file in binFiles)
        {
            var fileName = Path.GetFileName(file);
            if (fileName.StartsWith("ACTIVE_", StringComparison.OrdinalIgnoreCase))
                continue;

            var fi = new FileInfo(file);
            var hash = ComputeSha256(file);
            var fakeItem = new FakeFileInfo
            {
                FileName = fileName,
                BaseName = Path.GetFileNameWithoutExtension(file),
                Sha256 = hash,
                Size = fi.Length
            };

            if (discordHash != null && string.Equals(hash, discordHash, StringComparison.OrdinalIgnoreCase))
            {
                currentDiscordFake = fakeItem.BaseName;
            }

            if (gameHash != null && string.Equals(hash, gameHash, StringComparison.OrdinalIgnoreCase))
            {
                currentGameFake = fakeItem.BaseName;
            }

            fakes.Add(fakeItem);
        }

        return fakes.OrderBy(f => f.BaseName).ToList();
    }

    public bool SetActiveFake(string zapretPath, bool isDiscord, string fakeFileName)
    {
        var binPath = Path.Combine(zapretPath, "bin");
        var sourceFile = Path.Combine(binPath, fakeFileName);
        if (!File.Exists(sourceFile)) return false;

        var targetFile = Path.Combine(binPath, isDiscord ? "ACTIVE_DISCORD_UDP.bin" : "ACTIVE_GAME_UDP.bin");
        File.Copy(sourceFile, targetFile, overwrite: true);
        return true;
    }

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(stream);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    #endregion

    #region 3. Auto-Update Check Flag (utils\check_updates.enabled)

    public bool GetCheckUpdatesEnabled(string zapretPath)
    {
        var flagFile = Path.Combine(zapretPath, "utils", "check_updates.enabled");
        return File.Exists(flagFile);
    }

    public void SetCheckUpdatesEnabled(string zapretPath, bool enabled)
    {
        var utilsDir = Path.Combine(zapretPath, "utils");
        Directory.CreateDirectory(utilsDir);
        var flagFile = Path.Combine(utilsDir, "check_updates.enabled");

        if (enabled)
        {
            File.WriteAllText(flagFile, "ENABLED\r\n", new UTF8Encoding(false));
        }
        else if (File.Exists(flagFile))
        {
            File.Delete(flagFile);
        }
    }

    #endregion

    #region 3.5. YouTube WS (utils\youtube_ws.enabled)

    public string GetYoutubeWsMode(string zapretPath)
    {
        var flagFile = Path.Combine(zapretPath, "utils", "youtube_ws.enabled");
        if (!File.Exists(flagFile))
        {
            return "ws-disorder";
        }

        try
        {
            foreach (var rawLine in File.ReadAllLines(flagFile))
            {
                var line = rawLine.Trim();
                if (line.StartsWith("mode=", StringComparison.OrdinalIgnoreCase))
                {
                    var val = line.Substring(5).Trim().ToLowerInvariant();
                    if (val is "disabled" or "ws-fake" or "ws-disorder" or "ws-disorder2")
                        return val;
                }
            }
        }
        catch
        {
            // fallback
        }

        return "ws-disorder";
    }

    public void SaveYoutubeWsMode(string zapretPath, string mode)
    {
        var utilsDir = Path.Combine(zapretPath, "utils");
        Directory.CreateDirectory(utilsDir);
        var flagFile = Path.Combine(utilsDir, "youtube_ws.enabled");
        var normalized = (mode ?? "ws-disorder").Trim().ToLowerInvariant();
        if (normalized is not ("disabled" or "ws-fake" or "ws-disorder" or "ws-disorder2"))
        {
            normalized = "ws-disorder";
        }
        File.WriteAllText(flagFile, $"mode={normalized}\r\n", new UTF8Encoding(false));
    }

    #endregion

    #region 4. IPSet Filter Mode (lists\ipset-all.txt)

    public string GetIpSetFilterMode(string zapretPath)
    {
        var listFile = Path.Combine(zapretPath, "lists", "ipset-all.txt");
        if (!File.Exists(listFile)) return "none";

        var lines = File.ReadAllLines(listFile)
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .ToList();

        if (lines.Count == 0) return "any";
        if (lines.Any(l => l.Contains("203.0.113.113/32"))) return "none";
        return "loaded";
    }

    public bool SetIpSetFilterMode(string zapretPath, string targetMode)
    {
        var listsDir = Path.Combine(zapretPath, "lists");
        Directory.CreateDirectory(listsDir);

        var listFile = Path.Combine(listsDir, "ipset-all.txt");
        var backupFile = Path.Combine(listsDir, "ipset-all.txt.backup");

        var currentMode = GetIpSetFilterMode(zapretPath);
        if (string.Equals(currentMode, targetMode, StringComparison.OrdinalIgnoreCase))
            return true;

        if (targetMode.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(listFile) && !currentMode.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(listFile, backupFile, overwrite: true);
            }
            File.WriteAllText(listFile, "203.0.113.113/32\r\n", new UTF8Encoding(false));
            return true;
        }

        if (targetMode.Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(listFile) && currentMode.Equals("loaded", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(listFile, backupFile, overwrite: true);
            }
            File.WriteAllText(listFile, string.Empty, new UTF8Encoding(false));
            return true;
        }

        if (targetMode.Equals("loaded", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(backupFile))
            {
                File.Copy(backupFile, listFile, overwrite: true);
                return true;
            }
            // If no backup, caller can sync/download from repository
            return false;
        }

        return false;
    }

    #endregion

    #region 5. Hosts File Check (Windows Hosts vs Flowseal repo)

    public async Task<(bool isUpToDate, string details)> CheckHostsFileAsync()
    {
        var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        if (!File.Exists(hostsPath))
        {
            return (false, "Файл hosts не найден в C:\\Windows\\System32\\drivers\\etc\\hosts");
        }

        try
        {
            var url = $"https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/hosts?t={Guid.NewGuid():N}";
            var repoHosts = await HttpClient.GetStringAsync(url);
            var repoLines = repoHosts.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                     .Select(l => l.Trim())
                                     .Where(l => !string.IsNullOrEmpty(l))
                                     .ToList();

            if (repoLines.Count == 0)
                return (true, "Файл hosts из репозитория пуст.");

            var firstLine = repoLines.First();
            var lastLine = repoLines.Last();

            var localHosts = await File.ReadAllTextAsync(hostsPath);
            var containsFirst = localHosts.Contains(firstLine, StringComparison.OrdinalIgnoreCase);
            var containsLast = localHosts.Contains(lastLine, StringComparison.OrdinalIgnoreCase);

            if (containsFirst && containsLast)
            {
                return (true, "Файл hosts актуален (все ключевые записи репозитория присутствуют).");
            }

            return (false, "Файл hosts устарел или не содержит записей репозитория Flowseal.");
        }
        catch (Exception ex)
        {
            return (false, $"Ошибка проверки онлайн-hosts: {ex.Message}");
        }
    }

    public void OpenHostsFileInNotepad()
    {
        var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
        Process.Start(new ProcessStartInfo
        {
            FileName = "notepad.exe",
            Arguments = $"\"{hostsPath}\"",
            UseShellExecute = true
        });
    }

    #endregion

    #region 6. Full Diagnostics (12 checks matching service.bat)

    public async Task<List<DiagnosticItem>> RunDiagnosticsAsync(string zapretPath)
    {
        var results = new List<DiagnosticItem>();

        await Task.Run(() =>
        {
            // 1. Zapret directory check
            if (Directory.Exists(zapretPath))
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Путь установки Zapret",
                    Severity = DiagnosticSeverity.Success,
                    Message = $"Папка найдена: {zapretPath}"
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Путь установки Zapret",
                    Severity = DiagnosticSeverity.Error,
                    Message = "Папка установки не существует!",
                    Recommendation = "Укажите верный путь к папке Flowseal Zapret."
                });
            }

            // 2. Base Filtering Engine (BFE)
            try
            {
                using var bfe = new ServiceController("BFE");
                if (bfe.Status == ServiceControllerStatus.Running)
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Служба Base Filtering Engine (BFE)",
                        Severity = DiagnosticSeverity.Success,
                        Message = "Служба BFE запущена и активна."
                    });
                }
                else
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Служба Base Filtering Engine (BFE)",
                        Severity = DiagnosticSeverity.Error,
                        Message = $"Служба BFE в состоянии {bfe.Status}. Без неё winws/WinDivert не могут работать!",
                        Recommendation = "Запустите службу BFE через services.msc."
                    });
                }
            }
            catch (Exception ex)
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Служба Base Filtering Engine (BFE)",
                    Severity = DiagnosticSeverity.Warning,
                    Message = $"Не удалось опросить BFE: {ex.Message}"
                });
            }

            // 3. System Proxy Check
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
                var proxyEnable = key?.GetValue("ProxyEnable") as int? ?? 0;
                var proxyServer = key?.GetValue("ProxyServer") as string;
                if (proxyEnable == 1 && !string.IsNullOrWhiteSpace(proxyServer))
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Системный прокси Windows",
                        Severity = DiagnosticSeverity.Warning,
                        Message = $"Включен системный прокси: {proxyServer}",
                        Recommendation = "Если вы не используете прокси намеренно, отключите его в настройках сети."
                    });
                }
                else
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Системный прокси Windows",
                        Severity = DiagnosticSeverity.Success,
                        Message = "Системный прокси отключен."
                    });
                }
            }
            catch
            {
                // ignore
            }

            // 4. TCP Timestamps Check
            try
            {
                var psi = new ProcessStartInfo("netsh", "interface tcp show global")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                var outText = proc?.StandardOutput.ReadToEnd() ?? string.Empty;
                proc?.WaitForExit();

                if (outText.Contains("timestamps", StringComparison.OrdinalIgnoreCase) &&
                    outText.Contains("enabled", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Метки времени TCP (Timestamps)",
                        Severity = DiagnosticSeverity.Success,
                        Message = "TCP Timestamps включены (оптимально для winws)."
                    });
                }
                else
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Метки времени TCP (Timestamps)",
                        Severity = DiagnosticSeverity.Warning,
                        Message = "TCP Timestamps отключены. Это может ухудшать стабильность обхода DPI.",
                        Recommendation = "Нажмите кнопку «Включить TCP Timestamps»."
                    });
                }
            }
            catch
            {
                // ignore
            }

            // 5. Conflicting process: Adguard
            var adguardRunning = Process.GetProcessesByName("AdguardSvc").Length > 0;
            if (adguardRunning)
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Конфликтный процесс Adguard",
                    Severity = DiagnosticSeverity.Warning,
                    Message = "Обнаружен процесс AdguardSvc.exe. Adguard может блокировать или конфликтовать с Discord/Zapret.",
                    Recommendation = "Рекомендуется приостановить Adguard при использовании Zapret."
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Конфликтный процесс Adguard",
                    Severity = DiagnosticSeverity.Success,
                    Message = "Процесс AdguardSvc не запущен."
                });
            }

            // 6. Conflicting network services (Killer, Intel Connectivity, CheckPoint, SmartByte, GoodbyeDPI, etc.)
            var conflictList = new List<string>();
            CheckServiceExists("Killer", conflictList);
            CheckServiceExists("Intel Connectivity", conflictList);
            CheckServiceExists("TracSrvWrapper", conflictList);
            CheckServiceExists("EPWD", conflictList);
            CheckServiceExists("SmartByte", conflictList);
            CheckServiceExists("GoodbyeDPI", conflictList);
            CheckServiceExists("discordfix_zapret", conflictList);
            CheckServiceExists("winws1", conflictList);
            CheckServiceExists("winws2", conflictList);

            if (conflictList.Count > 0)
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Конфликтные службы фильтрации",
                    Severity = DiagnosticSeverity.Error,
                    Message = $"Обнаружены потенциально конфликтные службы: {string.Join(", ", conflictList)}",
                    Recommendation = "Нажмите «Удалить конфликтные службы» или отключите их вручную."
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Конфликтные службы фильтрации",
                    Severity = DiagnosticSeverity.Success,
                    Message = "Сторонних конфликтующих служб перехвата трафика не обнаружено."
                });
            }

            // 7. Cyrillic characters in Zapret path
            if (Regex.IsMatch(zapretPath, @"[\u0400-\u04FF]"))
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Символы кириллицы в пути",
                    Severity = DiagnosticSeverity.Warning,
                    Message = "В пути установки содержатся русские буквы. Некоторые драйверы могут давать сбой.",
                    Recommendation = "Рекомендуется переместить Zapret в путь без пробелов и кириллицы (например C:\\zapret)."
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Символы кириллицы в пути",
                    Severity = DiagnosticSeverity.Success,
                    Message = "Путь к папке содержит только латинские символы."
                });
            }

            // 8. OneDrive Path Check
            var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            if (!string.IsNullOrEmpty(oneDrive) && zapretPath.StartsWith(oneDrive, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Размещение в облачной папке OneDrive",
                    Severity = DiagnosticSeverity.Warning,
                    Message = "Zapret находится внутри папки OneDrive. Облачная синхронизация может блокировать драйверы.",
                    Recommendation = "Переместите папку Zapret на локальный диск вне OneDrive."
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Размещение в облачной папке OneDrive",
                    Severity = DiagnosticSeverity.Success,
                    Message = "Папка находится вне OneDrive."
                });
            }

            // 9. WinDivert driver files
            var binPath = Path.Combine(zapretPath, "bin");
            var sysFiles = Directory.Exists(binPath) ? Directory.GetFiles(binPath, "*.sys") : Array.Empty<string>();
            if (sysFiles.Length > 0)
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Файлы драйвера WinDivert",
                    Severity = DiagnosticSeverity.Success,
                    Message = $"Драйвер WinDivert обнаружен в bin\\ ({Path.GetFileName(sysFiles[0])})."
                });
            }
            else
            {
                results.Add(new DiagnosticItem
                {
                    Title = "Файлы драйвера WinDivert",
                    Severity = DiagnosticSeverity.Error,
                    Message = "В папке bin\\ отсутствует файл WinDivert64.sys!",
                    Recommendation = "Проверьте карантин антивируса или переустановите Zapret."
                });
            }

            // 10. WinDivert zombie service conflict
            try
            {
                using var sc = new ServiceController("WinDivert");
                var winwsRunning = Process.GetProcessesByName("winws").Length > 0
                    || Process.GetProcessesByName("winws2").Length > 0;
                if (!winwsRunning && (sc.Status == ServiceControllerStatus.Running || sc.Status == ServiceControllerStatus.StopPending))
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Зависший драйвер WinDivert",
                        Severity = DiagnosticSeverity.Warning,
                        Message = "winws.exe / winws2.exe не запущен, однако драйвер WinDivert остался активным в ядре.",
                        Recommendation = "Нажмите «Удалить конфликтные службы» для очистки драйвера WinDivert."
                    });
                }
            }
            catch
            {
                // service not installed - normal
            }

            // 11. Hosts file YouTube redirect check
            var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");
            if (File.Exists(hostsPath))
            {
                try
                {
                    var hostsContent = File.ReadAllText(hostsPath);
                    if (hostsContent.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                        hostsContent.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(new DiagnosticItem
                        {
                            Title = "Записи YouTube в файле hosts",
                            Severity = DiagnosticSeverity.Warning,
                            Message = "Файл hosts содержит записи для youtube.com / youtu.be. Это может блокировать видео.",
                            Recommendation = "Удалите строки с youtube.com из файла hosts."
                        });
                    }
                    else
                    {
                        results.Add(new DiagnosticItem
                        {
                            Title = "Записи YouTube в файле hosts",
                            Severity = DiagnosticSeverity.Success,
                            Message = "Файл hosts не блокирует домены YouTube."
                        });
                    }
                }
                catch
                {
                    // ignore
                }
            }

            // 12. Secure DNS / DoH Check
            try
            {
                var dohFound = false;
                using var key = Registry.LocalMachine.OpenSubKey(@"System\CurrentControlSet\Services\Dnscache\InterfaceSpecificParameters");
                if (key != null)
                {
                    foreach (var subName in key.GetSubKeyNames())
                    {
                        using var sub = key.OpenSubKey(subName);
                        var dohFlags = sub?.GetValue("DohFlags") as int? ?? 0;
                        if (dohFlags > 0)
                        {
                            dohFound = true;
                            break;
                        }
                    }
                }

                if (dohFound)
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Безопасный DNS (DoH / Encrypted DNS)",
                        Severity = DiagnosticSeverity.Success,
                        Message = "В Windows настроен шифрованный DNS (DoH)."
                    });
                }
                else
                {
                    results.Add(new DiagnosticItem
                    {
                        Title = "Безопасный DNS (DoH / Encrypted DNS)",
                        Severity = DiagnosticSeverity.Warning,
                        Message = "Системный DoH не включен. Убедитесь, что безопасный DNS настроен хотя бы в браузере.",
                        Recommendation = "Включите Secure DNS в настройках браузера (Cloudflare / Google)."
                    });
                }
            }
            catch
            {
                // ignore
            }
        });

        return results;
    }

    private static void CheckServiceExists(string serviceNamePart, List<string> foundList)
    {
        try
        {
            var services = ServiceController.GetServices();
            foreach (var s in services)
            {
                if (s.ServiceName.Contains(serviceNamePart, StringComparison.OrdinalIgnoreCase) ||
                    s.DisplayName.Contains(serviceNamePart, StringComparison.OrdinalIgnoreCase))
                {
                    foundList.Add(s.ServiceName);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    #endregion

    #region 7. Quick Fix Tools

    public bool EnableTcpTimestamps()
    {
        try
        {
            var psi = new ProcessStartInfo("netsh", "interface tcp set global timestamps=enabled")
            {
                Verb = "runas",
                UseShellExecute = true,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            var proc = Process.Start(psi);
            proc?.WaitForExit();
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public (int closedCount, int clearedCount) ClearDiscordCache()
    {
        var procNames = new[] { "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment" };
        var closed = 0;
        foreach (var name in procNames)
        {
            var procs = Process.GetProcessesByName(name);
            foreach (var p in procs)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(2000);
                    closed++;
                }
                catch { }
            }
        }

        var cleared = 0;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var discordDirs = new[] { "discord", "discordptb", "discordcanary", "discorddevelopment" };
        var cacheSubDirs = new[] { "Cache", "Code Cache", "GPUCache" };

        foreach (var dd in discordDirs)
        {
            var basePath = Path.Combine(appData, dd);
            if (!Directory.Exists(basePath)) continue;

            foreach (var sub in cacheSubDirs)
            {
                var target = Path.Combine(basePath, sub);
                if (Directory.Exists(target))
                {
                    try
                    {
                        Directory.Delete(target, recursive: true);
                        cleared++;
                    }
                    catch { }
                }
            }
        }

        return (closed, cleared);
    }

    public int RemoveConflictingServices()
    {
        var servicesToRemove = new[] { "GoodbyeDPI", "discordfix_zapret", "winws1", "winws2", "WinDivert", "WinDivert14" };
        var removed = 0;
        foreach (var s in servicesToRemove)
        {
            try
            {
                using var sc = new ServiceController(s);
                try { sc.Stop(); sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(2)); } catch { }
            }
            catch { }

            try
            {
                var psi = new ProcessStartInfo("sc.exe", $"delete \"{s}\"")
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                var proc = Process.Start(psi);
                proc?.WaitForExit();
                if (proc?.ExitCode == 0) removed++;
            }
            catch { }
        }

        return removed;
    }

    public void RunConfigurationTests(string zapretPath)
    {
        var scriptPath = Path.Combine(zapretPath, "utils", "test zapret.ps1");
        if (!File.Exists(scriptPath)) return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
            WorkingDirectory = zapretPath,
            UseShellExecute = true
        });
    }

    #endregion
}
