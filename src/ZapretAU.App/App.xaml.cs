using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ZapretAU.Windows.Services;

namespace ZapretAU.App;

public partial class App : Application
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);
    private const int AttachParentProcess = -1;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (s, args) =>
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Logs");
                Directory.CreateDirectory(logDir);
                File.WriteAllText(Path.Combine(logDir, "crash.log"), args.Exception.ToString());
            }
            catch
            {
            }
            MessageBox.Show($"Произошла ошибка: {args.Exception.Message}", "Ошибка Zapret-AU", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        if (e.Args.Length > 0 && (e.Args[0] == "--diag" || e.Args[0] == "-d"))
        {
            var outputLines = new List<string>
            {
                "=== Zapret-AU: Диагностический запуск (Этап 1) ==="
            };

            var statusService = new ZapretStatusService();
            var scanner = statusService.Scanner;
            var installations = scanner.FindAllInstallations();

            outputLines.Add($"Найдено подходящих установок Flowseal Zapret: {installations.Count}");
            foreach (var inst in installations)
            {
                outputLines.Add("");
                outputLines.Add($"[Папка]: {inst.FolderPath}");
                outputLines.Add($"  Версия (service.bat): {inst.Version}");
                outputLines.Add($"  Структура валидна: {inst.IsValidStructure}");
                outputLines.Add($"  IPSet режим: {inst.IpSetDescription}");
                outputLines.Add($"  Game Filter: {inst.GameFilter.Summary}");
                outputLines.Add($"  check_updates.enabled: {(inst.CheckUpdatesEnabled ? "Да" : "Нет")}");
                outputLines.Add($"  Найдено BAT-стратегий: {inst.AvailableStrategies.Count}");
                if (inst.AvailableStrategies.Count > 0)
                {
                    outputLines.Add($"  Первые стратегии: {string.Join(", ", inst.AvailableStrategies.Take(4))}");
                }

                var status = statusService.GetRuntimeStatus(inst.FolderPath);
                outputLines.Add($"  Состояние выполнения: {status.ExecutionModeDescription}");
                outputLines.Add($"  Служба Windows (zapret): {status.ServiceState} (принадлежит папке: {status.ServiceBelongsToInstallation})");
                if (status.RunningProcessIds.Count > 0)
                {
                    outputLines.Add($"  Активные PID winws.exe: {string.Join(", ", status.RunningProcessIds)}");
                    if (!string.IsNullOrEmpty(status.RunningProcessCommandLine))
                    {
                        outputLines.Add($"  Командная строка winws: {status.RunningProcessCommandLine.Substring(0, Math.Min(120, status.RunningProcessCommandLine.Length))}...");
                    }
                }
                outputLines.Add($"  Сводка: {status.StatusSummary}");
            }

            outputLines.Add("=== Диагностика завершена ===");
            File.WriteAllLines("diag_output.txt", outputLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }
}
