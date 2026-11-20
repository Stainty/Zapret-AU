using System.IO;
using System.Threading;
using System.Windows;
using ZapretAU.Core.Models;
using ZapretAU.Core.Services;
using ZapretAU.Core.Utils;
using ZapretAU.Lite.Services;
using ZapretAU.Lite.ViewModels;
using ZapretAU.Windows.Services;

namespace ZapretAU.Lite;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    public static bool StartMinimized { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Check for test arguments first
        if (e.Args.Length > 0 && e.Args[0] == "--test-lite-stage4")
        {
            RunStage4AutomatedTest();
            return;
        }

        // Single instance check for Lite edition
        const string mutexName = "Local\\ZapretAU_Lite_SingleInstance_Mutex";
        _singleInstanceMutex = new Mutex(true, mutexName, out bool isOnlyInstance);
        if (!isOnlyInstance)
        {
            MessageBox.Show(
                "Экземпляр Zapret-AU Lite уже запущен в системном трее.",
                "Zapret-AU Lite", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "-minimized", StringComparison.OrdinalIgnoreCase)))
        {
            StartMinimized = true;
        }

        DispatcherUnhandledException += (s, args) =>
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Logs");
                Directory.CreateDirectory(logDir);
                File.WriteAllText(Path.Combine(logDir, "lite_crash.log"), args.Exception.ToString());
            }
            catch { }
            MessageBox.Show($"Произошла ошибка в Zapret-AU Lite: {args.Exception.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void RunStage4AutomatedTest()
    {
        var testLines = new List<string>
        {
            "=== Zapret-AU Lite: Автоматический тест Этапа 4 (Создание отдельной Lite-редакции) ==="
        };

        var tempTestFolder = Path.Combine(Path.GetTempPath(), "zapret_test_lite_stage4_" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(tempTestFolder);
            Directory.CreateDirectory(Path.Combine(tempTestFolder, "bin"));
            Directory.CreateDirectory(Path.Combine(tempTestFolder, "lists"));
            Directory.CreateDirectory(Path.Combine(tempTestFolder, "utils"));

            File.WriteAllText(Path.Combine(tempTestFolder, "bin", "winws.exe"), "dummy winws");
            File.WriteAllText(Path.Combine(tempTestFolder, "service.bat"), "@set LOCAL_VERSION=1.10.4\r\n");
            File.WriteAllText(Path.Combine(tempTestFolder, "general.bat"), "@echo off\r\n\"%BIN%winws.exe\" --wf-tcp=80,443\r\n");
            File.WriteAllText(Path.Combine(tempTestFolder, "lists", "ipset-all.txt"), "203.0.113.113/32\r\n");

            // 1. Test Lite ViewModel standalone initialization
            testLines.Add("1. Тестирование LiteViewModel: инициализация и автоматическое обнаружение установки:");
            var settingsService = new SettingsService();
            var settings = settingsService.LoadSettings();
            settings.LastInstallationPath = tempTestFolder;
            settingsService.SaveSettings(settings);

            var vm = new LiteViewModel();
            var resolveTask = Task.Run(async () => await vm.ResolveInstallationAsync());
            resolveTask.Wait(TimeSpan.FromSeconds(10));

            var hasValidInst = vm.HasValidInstallation;
            var verText = vm.InstalledVersionText;
            var modeText = vm.LaunchModeText;
            var statusOk = vm.StatusTitle.Contains("Всё работает") || vm.StatusTitle.Contains("Подключена");

            testLines.Add($"   Обнаружение: HasValidInstallation={hasValidInst}, Версия={verText}, Режим={modeText}, Статус={vm.StatusTitle}");
            testLines.Add($"   Результат обнаружения установки: {(hasValidInst && verText == "1.10.4" ? "УСПЕШНО" : "ОШИБКА")}");

            // 2. Verify that Lite interface has NO manual strategy management or service uninstall commands
            testLines.Add("2. Проверка отсутствия команд ручного управления в LiteViewModel:");
            var vmType = typeof(LiteViewModel);
            var propNames = vmType.GetProperties().Select(p => p.Name).ToList();

            var forbiddenControls = new[] { "SelectedStrategy", "InstallServiceCommand", "UninstallServiceCommand", "GameFilterMode", "AvailableStrategies" };
            var foundForbidden = forbiddenControls.Where(f => propNames.Contains(f)).ToList();

            var noForbiddenProps = foundForbidden.Count == 0;
            testLines.Add($"   Запрещённые элементы ручного управления (стратегии, служба, фильтры): найдено {foundForbidden.Count} ({string.Join(", ", foundForbidden)})");
            testLines.Add($"   Результат изоляции интерфейса: {(noForbiddenProps ? "УСПЕШНО (интерфейс строго ограничен)" : "ОШИБКА")}");

            // 3. Test mutual exclusion / InstallationLock in Lite
            testLines.Add("3. Тестирование блокировки параллельного обновления (InstallationLock):");
            using (var lockHandle = InstallationLock.TryAcquire(tempTestFolder))
            {
                var lockAcquired = lockHandle != null;
                var isLocked = InstallationLock.IsLocked(tempTestFolder);
                testLines.Add($"   Установка заблокирована для параллельных транзакций: {lockAcquired && isLocked}");
                testLines.Add($"   Результат блокировки: {(lockAcquired && isLocked ? "УСПЕШНО" : "ОШИБКА")}");
            }

            // 4. Test Single-instance mutex logic
            testLines.Add("4. Тестирование защиты от запуска двух копий Lite (SingleInstance Mutex):");
            using var testMutex = new Mutex(true, "Local\\ZapretAU_Lite_Test_Mutex", out bool createdNew);
            using var testMutex2 = new Mutex(true, "Local\\ZapretAU_Lite_Test_Mutex", out bool createdNew2);
            var singleInstanceWorked = createdNew && !createdNew2;
            testLines.Add($"   Первый экземпляр создан: {createdNew}, Второй заблокирован: {!createdNew2}");
            testLines.Add($"   Результат single-instance: {(singleInstanceWorked ? "УСПЕШНО" : "ОШИБКА")}");

            var allPassed = hasValidInst && noForbiddenProps && singleInstanceWorked;
            testLines.Add(allPassed
                ? "=== Все тесты Этапа 4 пройдены успешно! ==="
                : "=== Тест Этапа 4 завершился с ошибками ===");
        }
        catch (Exception ex)
        {
            testLines.Add($"ОШИБКА ТЕСТА: {ex}");
        }
        finally
        {
            if (Directory.Exists(tempTestFolder))
            {
                try { Directory.Delete(tempTestFolder, true); } catch { }
            }
        }

        File.WriteAllLines("lite_stage4_test_output.txt", testLines, System.Text.Encoding.UTF8);
        Shutdown(0);
    }
}
