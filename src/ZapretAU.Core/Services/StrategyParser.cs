using System.Text.RegularExpressions;
using ZapretAU.Core.Models;

namespace ZapretAU.Core.Services;

public class StrategyParser
{
    public StrategyLaunchConfig ParseStrategy(string installationPath, string batFileName)
    {
        var batPath = Path.Combine(installationPath, batFileName);
        var strategyName = Path.GetFileNameWithoutExtension(batFileName);

        var config = new StrategyLaunchConfig
        {
            StrategyName = strategyName,
            BatFileName = batFileName,
            WinwsExecutablePath = Path.Combine(installationPath, "bin", "winws.exe")
        };

        if (!File.Exists(batPath))
        {
            config.ParseErrorMessage = $"Файл стратегии не найден: {batPath}";
            return config;
        }

        try
        {
            var lines = File.ReadAllLines(batPath);
            var (gameFilterTcp, gameFilterUdp) = ResolveGameFilterPorts(installationPath);

            var rawCommandBuilder = new System.Text.StringBuilder();
            bool capture = false;

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();

                if (!capture)
                {
                    var winwsIdx = line.IndexOf("winws.exe", StringComparison.OrdinalIgnoreCase);
                    if (winwsIdx >= 0)
                    {
                        capture = true;
                        var afterWinws = line.Substring(winwsIdx + "winws.exe".Length);
                        // Strip closing quote if any: e.g. "%BIN%winws.exe" -> afterWinws is " --wf-tcp...
                        if (afterWinws.StartsWith("\"")) afterWinws = afterWinws.Substring(1);
                        AppendArgLine(rawCommandBuilder, afterWinws);
                    }
                }
                else
                {
                    // Continuation line
                    AppendArgLine(rawCommandBuilder, line);
                }

                if (capture && !line.EndsWith("^"))
                {
                    // End of multi-line continuation
                    break;
                }
            }

            var mergedArgs = rawCommandBuilder.ToString().Trim();
            if (string.IsNullOrEmpty(mergedArgs))
            {
                config.ParseErrorMessage = "Не удалось извлечь аргументы winws.exe из файла стратегии.";
                return config;
            }

            // Variable substitutions
            var binDir = Path.GetFullPath(Path.Combine(installationPath, "bin")).TrimEnd('\\') + "\\";
            var listsDir = Path.GetFullPath(Path.Combine(installationPath, "lists")).TrimEnd('\\') + "\\";
            var rootDir = Path.GetFullPath(installationPath).TrimEnd('\\') + "\\";

            mergedArgs = Regex.Replace(mergedArgs, @"%BIN%", binDir, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%LISTS%", listsDir, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%~dp0", rootDir, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%~n0", strategyName, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%GameFilterTCP%", gameFilterTcp, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%GameFilterUDP%", gameFilterUdp, RegexOptions.IgnoreCase);
            mergedArgs = Regex.Replace(mergedArgs, @"%GameFilter%", "12", RegexOptions.IgnoreCase);

            // Clean multiple consecutive spaces
            mergedArgs = Regex.Replace(mergedArgs, @"\s+", " ").Trim();

            config.Arguments = mergedArgs;
            config.FullServiceCommandLine = $"\"{config.WinwsExecutablePath}\" {mergedArgs}";
            config.IsParsedSuccessfully = true;

            return config;
        }
        catch (Exception ex)
        {
            config.ParseErrorMessage = $"Ошибка разбора файла стратегии: {ex.Message}";
            return config;
        }
    }

    private static void AppendArgLine(System.Text.StringBuilder sb, string line)
    {
        var trimmed = line.Trim();
        if (trimmed.EndsWith("^"))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();
        }

        if (sb.Length > 0) sb.Append(' ');
        sb.Append(trimmed);
    }

    private static (string Tcp, string Udp) ResolveGameFilterPorts(string installationPath)
    {
        var gameFlagFile = Path.Combine(installationPath, "utils", "game_filter.enabled");
        if (!File.Exists(gameFlagFile))
        {
            return ("12", "12");
        }

        try
        {
            string mode = "disabled";
            string tcpPorts = "1024-65535";
            string udpPorts = "1024-65535";

            foreach (var line in File.ReadAllLines(gameFlagFile))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("#") || string.IsNullOrEmpty(trimmed)) continue;

                var parts = trimmed.Split('=', 2);
                var key = parts[0].Trim().ToLowerInvariant();
                var val = parts.Length > 1 ? parts[1].Trim() : string.Empty;

                if (key == "mode") mode = val.ToLowerInvariant();
                else if (key == "all") mode = "all";
                else if (key == "tcp")
                {
                    if (string.IsNullOrEmpty(val)) mode = "tcp";
                    else tcpPorts = val;
                }
                else if (key == "udp")
                {
                    if (string.IsNullOrEmpty(val)) mode = "udp";
                    else udpPorts = val;
                }
            }

            return mode switch
            {
                "all" => (tcpPorts, udpPorts),
                "tcp" => (tcpPorts, "12"),
                "udp" => ("12", udpPorts),
                _ => ("12", "12")
            };
        }
        catch
        {
            return ("12", "12");
        }
    }
}
