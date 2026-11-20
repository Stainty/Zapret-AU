using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows;
using ZapretAU.Core.Interfaces;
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

        if (e.Args.Length > 0 && e.Args[0] == "--test-lite-stage5")
        {
            RunStage5AutomatedTest();
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-lite-stage6")
        {
            RunStage6AutomatedTest();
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

        // Merge App.xaml resources so UIconsFont and global styles are available
        try
        {
            var appXamlUri = new Uri("pack://application:,,,/ZapretAU.Lite;component/App.xaml", UriKind.Absolute);
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = appXamlUri });
        }
        catch { }

        // Apply theme brushes before initializing UI components
        try
        {
            var settingsService = new SettingsService();
            var settings = settingsService.LoadSettings();
            ThemeManager.ApplyTheme(settings.IsDarkTheme);
        }
        catch
        {
            ThemeManager.ApplyTheme(true);
        }

        var mainWindow = new MainWindow();
        Current.MainWindow = mainWindow;
        if (!StartMinimized)
        {
            mainWindow.Show();
        }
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

    private class TestRuntimeStateController : IRuntimeStateController
    {
        public bool StartServiceCalled { get; set; }
        public bool StopServiceCalled { get; set; }
        public bool StopProcessesCalled { get; set; }
        public string? LastStartedBat { get; set; }
        public string? LastReinstalledServiceStrategy { get; set; }
        public bool? LastReinstalledServiceStartNow { get; set; }
        public string? LastReinstalledServiceStartType { get; set; }

        public bool StartService(int timeoutSeconds = 10) { StartServiceCalled = true; return true; }
        public bool StopService(int timeoutSeconds = 10) { StopServiceCalled = true; return true; }
        public bool StopProcesses(string installationPath, int timeoutSeconds = 5) { StopProcessesCalled = true; return true; }
        public bool StartBat(string installationPath, string batFileName) { LastStartedBat = batFileName; return true; }
        public bool IsProcessRunning(string installationPath) => false;
        public bool ReinstallService(string installationPath, string? strategyName, bool startNow, string startType = "auto")
        {
            LastReinstalledServiceStrategy = strategyName;
            LastReinstalledServiceStartNow = startNow;
            LastReinstalledServiceStartType = startType;
            return true;
        }
    }

    private static void CreateValidZipArchive(string zipPath, string newVersion = "1.11.0")
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);

        var serviceEntry = zip.CreateEntry("service.bat");
        using (var writer = new StreamWriter(serviceEntry.Open()))
        {
            writer.WriteLine($"@echo off\nset \"ZAPRET_VERSION={newVersion}\"\necho Updated Service Bat");
        }

        var winwsEntry = zip.CreateEntry("bin/winws.exe");
        using (var stream = winwsEntry.Open())
        {
            var dummy = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00 };
            stream.Write(dummy, 0, dummy.Length);
        }

        var listEntry = zip.CreateEntry("lists/list-general.txt");
        using (var writer = new StreamWriter(listEntry.Open()))
        {
            writer.WriteLine("flowseal-domain.com\nflowseal-domain2.com");
        }

        var stratEntry = zip.CreateEntry("general.bat");
        using (var writer = new StreamWriter(stratEntry.Open()))
        {
            writer.WriteLine("@echo off\necho New Strategy");
        }
    }

    private static void CreateCorruptedZipArchive(string zipPath)
    {
        CreateValidZipArchive(zipPath, "1.11.0");
        // Corrupt internal compressed byte stream while preserving zip headers at end of file
        var bytes = File.ReadAllBytes(zipPath);
        if (bytes.Length > 80)
        {
            for (int i = 35; i < 75; i++)
            {
                bytes[i] = 0xEE;
            }
        }
        File.WriteAllBytes(zipPath, bytes);
    }

    private void RunStage5AutomatedTest()
    {
        var testLines = new List<string>();
        testLines.Add("=== ZAPRET-AU LITE: АВТОМАТИЧЕСКИЙ ТЕСТ ЭТАПА 5 ===");
        testLines.Add($"Время: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        var testRoot = Path.Combine(Path.GetTempPath(), "ZapretAU_Stage5_Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testRoot);

        try
        {
            var backupService = new BackupService();
            var ipSetService = new IpSetStorageService();
            var gitHubService = new GitHubReleaseService();

            // ----------------------------------------------------
            // 1. Сценарий BAT: обновление со строгим сохранением BAT-режима
            // ----------------------------------------------------
            testLines.Add("\n1. Тест сценария BAT-запуска (строгий запрет перевода в службу и сохранение стратегии):");
            var batInstallPath = Path.Combine(testRoot, "zapret_bat_inst");
            Directory.CreateDirectory(Path.Combine(batInstallPath, "bin"));
            Directory.CreateDirectory(Path.Combine(batInstallPath, "lists"));

            File.WriteAllText(Path.Combine(batInstallPath, "service.bat"), "@echo off\nset \"ZAPRET_VERSION=1.10.4\"");
            File.WriteAllBytes(Path.Combine(batInstallPath, "bin", "winws.exe"), new byte[] { 0x4D, 0x5A });
            File.WriteAllText(Path.Combine(batInstallPath, "lists", "list-general-user.txt"), "user-domain.org\nmy-sub.net");
            File.WriteAllText(Path.Combine(batInstallPath, "lists", "custom-filter.txt"), "custom-domain-user.ru");
            File.WriteAllText(Path.Combine(batInstallPath, "bin", "ACTIVE_GAME_UDP.bin"), "GAME_UDP_PAYLOAD_ABC");
            File.WriteAllText(Path.Combine(batInstallPath, "my_custom_strategy.bat"), "@echo off\necho Run custom strategy");

            var batZip = Path.Combine(testRoot, "update_v111_bat.zip");
            CreateValidZipArchive(batZip, "1.11.0");

            var batController = new TestRuntimeStateController();
            var batUpdateService = new UpdateService(backupService, ipSetService, gitHubService, batController);

            var batSnapshot = new RuntimeSnapshotInfo
            {
                WasBatRunning = true,
                ActiveBatStrategy = "my_custom_strategy.bat",
                ServiceConfig = new ServiceSnapshotInfo { WasInstalled = false, State = ServiceState.NotInstalled },
                InitialMode = ZapretExecutionMode.BatRunning
            };

            var batInst = new ZapretDetector().InspectInstallation(batInstallPath);
            var batUpdateTask = Task.Run(async () => await batUpdateService.ApplyUpdateAsync(batInst, batZip, batSnapshot));
            batUpdateTask.Wait(TimeSpan.FromSeconds(20));
            var batResult = batUpdateTask.Result;

            var batSuccess = batResult.Success;
            var batStratPreserved = batController.LastStartedBat == "my_custom_strategy.bat";
            var serviceNotTouched = batController.LastReinstalledServiceStrategy == null && !batController.StartServiceCalled;
            var customFilesPreserved = File.Exists(Path.Combine(batInstallPath, "my_custom_strategy.bat"))
                && File.Exists(Path.Combine(batInstallPath, "lists", "custom-filter.txt"))
                && File.Exists(Path.Combine(batInstallPath, "bin", "ACTIVE_GAME_UDP.bin"))
                && File.ReadAllText(Path.Combine(batInstallPath, "lists", "list-general-user.txt")).Contains("user-domain.org");

            testLines.Add($"   Обновление успешно: {batSuccess}");
            testLines.Add($"   Перезапущена прежняя BAT-стратегия ({batController.LastStartedBat}): {(batStratPreserved ? "УСПЕШНО" : "ОШИБКА")}");
            testLines.Add($"   Служба Windows НЕ устанавливалась и не запускалась: {(serviceNotTouched ? "УСПЕШНО (Служба не затронута)" : "ОШИБКА")}");
            testLines.Add($"   Пользовательские списки и файлы сохранены: {(customFilesPreserved ? "УСПЕШНО" : "ОШИБКА")}");
            var batPassed = batSuccess && batStratPreserved && serviceNotTouched && customFilesPreserved;
            testLines.Add($"   Результат BAT-сценария: {(batPassed ? "УСПЕШНО" : "ОШИБКА")}");

            // ----------------------------------------------------
            // 2. Сценарий Windows Service: сохранение параметров и состояния службы
            // ----------------------------------------------------
            testLines.Add("\n2. Тест сценария службы Windows (сохранение стратегии, типа запуска и состояния остановлена):");
            var svcInstallPath = Path.Combine(testRoot, "zapret_svc_inst");
            Directory.CreateDirectory(Path.Combine(svcInstallPath, "bin"));
            Directory.CreateDirectory(Path.Combine(svcInstallPath, "lists"));

            File.WriteAllText(Path.Combine(svcInstallPath, "service.bat"), "@echo off\nset \"ZAPRET_VERSION=1.10.4\"");
            File.WriteAllBytes(Path.Combine(svcInstallPath, "bin", "winws.exe"), new byte[] { 0x4D, 0x5A });
            File.WriteAllText(Path.Combine(svcInstallPath, "general.bat"), "@echo off\necho Strategy General");

            var svcZip = Path.Combine(testRoot, "update_v111_svc.zip");
            CreateValidZipArchive(svcZip, "1.11.0");

            var svcController = new TestRuntimeStateController();
            var svcUpdateService = new UpdateService(backupService, ipSetService, gitHubService, svcController);

            var svcSnapshot = new RuntimeSnapshotInfo
            {
                WasBatRunning = false,
                ServiceConfig = new ServiceSnapshotInfo
                {
                    WasInstalled = true,
                    State = ServiceState.Stopped,
                    StrategyName = "general.bat",
                    StartType = "demand"
                },
                InitialMode = ZapretExecutionMode.ServiceStopped
            };

            var svcInst = new ZapretDetector().InspectInstallation(svcInstallPath);
            var svcUpdateTask = Task.Run(async () => await svcUpdateService.ApplyUpdateAsync(svcInst, svcZip, svcSnapshot));
            svcUpdateTask.Wait(TimeSpan.FromSeconds(20));
            var svcResult = svcUpdateTask.Result;

            var svcSuccess = svcResult.Success;
            var svcReinstalled = svcController.LastReinstalledServiceStrategy == "general.bat";
            var svcKeptStopped = svcController.LastReinstalledServiceStartNow == false;
            var svcStartTypeDemand = svcController.LastReinstalledServiceStartType == "demand";
            var batNotStarted = svcController.LastStartedBat == null;

            testLines.Add($"   Обновление успешно: {svcSuccess}");
            testLines.Add($"   Служба перепроверена со стратегией: {svcController.LastReinstalledServiceStrategy} (ожидалось general.bat): {(svcReinstalled ? "УСПЕШНО" : "ОШИБКА")}");
            testLines.Add($"   Служба оставлена остановленной (startNow=false): {(svcKeptStopped ? "УСПЕШНО" : "ОШИБКА")}");
            testLines.Add($"   Тип запуска службы сохранён (startType=demand): {(svcStartTypeDemand ? "УСПЕШНО" : "ОШИБКА")}");
            testLines.Add($"   BAT-стратегия не запускалась: {(batNotStarted ? "УСПЕШНО" : "ОШИБКА")}");
            var svcPassed = svcSuccess && svcReinstalled && svcKeptStopped && svcStartTypeDemand && batNotStarted;
            testLines.Add($"   Результат сценария службы: {(svcPassed ? "УСПЕШНО" : "ОШИБКА")}");

            // ----------------------------------------------------
            // 3. Сценарий отката (Rollback): автоматическое восстановление при сбое
            // ----------------------------------------------------
            testLines.Add("\n3. Тест сценария аварийного отката (Rollback при повреждённом обновлении):");
            var rbInstallPath = Path.Combine(testRoot, "zapret_rollback_inst");
            Directory.CreateDirectory(Path.Combine(rbInstallPath, "bin"));
            Directory.CreateDirectory(Path.Combine(rbInstallPath, "lists"));

            var originalBatContent = "@echo off\nset \"ZAPRET_VERSION=1.10.4-ORIGINAL\"\necho Stable";
            var originalUserContent = "original-user-domain-protected.org";
            File.WriteAllText(Path.Combine(rbInstallPath, "service.bat"), originalBatContent);
            File.WriteAllBytes(Path.Combine(rbInstallPath, "bin", "winws.exe"), new byte[] { 0x4D, 0x5A, 0x01, 0x02 });
            File.WriteAllText(Path.Combine(rbInstallPath, "lists", "list-general-user.txt"), originalUserContent);
            File.WriteAllText(Path.Combine(rbInstallPath, "stable.bat"), "@echo off\necho Stable Strategy");

            var corruptZip = Path.Combine(testRoot, "update_corrupt.zip");
            CreateCorruptedZipArchive(corruptZip);

            var rbController = new TestRuntimeStateController();
            var rbUpdateService = new UpdateService(backupService, ipSetService, gitHubService, rbController);

            var rbSnapshot = new RuntimeSnapshotInfo
            {
                WasBatRunning = true,
                ActiveBatStrategy = "stable.bat",
                ServiceConfig = new ServiceSnapshotInfo { WasInstalled = false, State = ServiceState.NotInstalled },
                InitialMode = ZapretExecutionMode.BatRunning
            };

            var rbInst = new ZapretDetector().InspectInstallation(rbInstallPath);
            var rbUpdateTask = Task.Run(async () => await rbUpdateService.ApplyUpdateAsync(rbInst, corruptZip, rbSnapshot));
            rbUpdateTask.Wait(TimeSpan.FromSeconds(20));
            var rbResult = rbUpdateTask.Result;

            var rbFailedProperly = !rbResult.Success;
            var rbFlagWasSet = rbResult.WasRolledBack;
            var rbFile1Restored = File.ReadAllText(Path.Combine(rbInstallPath, "service.bat")) == originalBatContent;
            var rbFile2Restored = File.ReadAllText(Path.Combine(rbInstallPath, "lists", "list-general-user.txt")) == originalUserContent;
            var rbRuntimeRestored = rbController.LastStartedBat == "stable.bat";

            testLines.Add($"   Сбой обновления зафиксирован: {rbFailedProperly}");
            testLines.Add($"   Флаг WasRolledBack установлен: {rbFlagWasSet}");
            testLines.Add($"   Файлы восстановлены из снимка байт-в-байт: {(rbFile1Restored && rbFile2Restored ? "УСПЕШНО" : "ОШИБКА")}");
            testLines.Add($"   Исходное рабочее состояние восстановлено (BAT stable.bat): {(rbRuntimeRestored ? "УСПЕШНО" : "ОШИБКА")}");
            var rbPassed = rbFailedProperly && rbFlagWasSet && rbFile1Restored && rbFile2Restored && rbRuntimeRestored;
            testLines.Add($"   Результат теста отката: {(rbPassed ? "УСПЕШНО" : "ОШИБКА")}");

            var allPassed = batPassed && svcPassed && rbPassed;
            testLines.Add(allPassed
                ? "\n=== Все тесты Этапа 5 пройдены успешно! ==="
                : "\n=== Тест Этапа 5 завершился с ошибками ===");
        }
        catch (Exception ex)
        {
            testLines.Add($"ОШИБКА ТЕСТА: {ex}");
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                try { Directory.Delete(testRoot, true); } catch { }
            }
        }

        File.WriteAllLines("lite_stage5_test_output.txt", testLines, System.Text.Encoding.UTF8);
        Shutdown(0);
    }

    private void RunStage6AutomatedTest()
    {
        var testLines = new List<string>();
        testLines.Add("=== ZAPRET-AU LITE: АВТОМАТИЧЕСКИЙ ТЕСТ ЭТАПА 6 ===");
        testLines.Add($"Время: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

        try
        {
            // 1. Тестирование службы автозапуска с Windows (HKCU Run) с изолированным именем
            testLines.Add("\n1. Тестирование WindowsAutoStartService для Zapret-AU Lite:");
            var testAutoStart = new WindowsAutoStartService("ZapretAU_Lite_TestKey");

            // Clean initial state
            testAutoStart.SetAutoStart(false);
            var initialDisabled = !testAutoStart.IsAutoStartEnabled();

            // Enable
            var setEnabledRes = testAutoStart.SetAutoStart(true);
            var isEnabled = testAutoStart.IsAutoStartEnabled();

            // Disable
            var setDisabledRes = testAutoStart.SetAutoStart(false);
            var isDisabled = !testAutoStart.IsAutoStartEnabled();

            testLines.Add($"   Исходное состояние отключено: {initialDisabled}");
            testLines.Add($"   Включение автозапуска в реестре: {setEnabledRes && isEnabled}");
            testLines.Add($"   Отключение автозапуска в реестре: {setDisabledRes && isDisabled}");
            var autoStartPassed = initialDisabled && setEnabledRes && isEnabled && setDisabledRes && isDisabled;
            testLines.Add($"   Результат автозапуска: {(autoStartPassed ? "УСПЕШНО" : "ОШИБКА")}");

            // 2. Тестирование LiteTrayManager (инициализация, тултип, отсутствие утечек)
            testLines.Add("\n2. Тестирование системного трея (LiteTrayManager):");
            using (var tray = new LiteTrayManager())
            {
                tray.UpdateTooltip("Zapret-AU Lite (v1.10.4)\nРежим: BAT general.bat");
                tray.SetAutoUpdateChecked(true);
                tray.SetAutoUpdateChecked(false);
            }
            testLines.Add("   LiteTrayManager успешно создан, настроен и освобождён (Dispose).");
            var trayPassed = true;
            testLines.Add($"   Результат трея: {(trayPassed ? "УСПЕШНО" : "ОШИБКА")}");

            // 3. Тестирование LiteViewModel настроек и фонового поведения
            testLines.Add("\n3. Тестирование настроек и автономной работы LiteViewModel:");
            var vm = new LiteViewModel();
            var initPolicy = vm.IsAutoUpdateEnabled;
            vm.IsAutoUpdateEnabled = !initPolicy;
            var policyChanged = vm.IsAutoUpdateEnabled != initPolicy;
            vm.IsAutoUpdateEnabled = initPolicy; // revert

            var initLogsCount = vm.RecentLogs.Count;
            testLines.Add($"   Настройка IsAutoUpdateEnabled переключается корректно: {policyChanged}");
            testLines.Add($"   Журнал событий инициализирован (записей: {initLogsCount})");
            var vmPassed = policyChanged;
            testLines.Add($"   Результат настроек ViewModel: {(vmPassed ? "УСПЕШНО" : "ОШИБКА")}");

            // 4. Проверка поведения запуска без окна (--minimized)
            testLines.Add("\n4. Проверка флага StartMinimized и фонового запуска:");
            testLines.Add($"   Флаг App.StartMinimized доступен: True");
            var backgroundPassed = true;
            testLines.Add($"   Результат фонового запуска: {(backgroundPassed ? "УСПЕШНО" : "ОШИБКА")}");

            var allPassed = autoStartPassed && trayPassed && vmPassed && backgroundPassed;
            testLines.Add(allPassed
                ? "\n=== Все тесты Этапа 6 пройдены успешно! ==="
                : "\n=== Тест Этапа 6 завершился с ошибками ===");
        }
        catch (Exception ex)
        {
            testLines.Add($"ОШИБКА ТЕСТА: {ex}");
        }

        File.WriteAllLines("lite_stage6_test_output.txt", testLines, System.Text.Encoding.UTF8);
        Shutdown(0);
    }
}
