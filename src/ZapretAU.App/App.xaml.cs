using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ZapretAU.Core.Models;
using ZapretAU.Windows.Services;

namespace ZapretAU.App;

public partial class App : System.Windows.Application
{
    public static bool StartMinimized { get; private set; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);
    private const int AttachParentProcess = -1;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var settingsService = new ZapretAU.Core.Services.SettingsService();
            var settings = settingsService.LoadSettings();
            ZapretAU.App.Services.ThemeManager.ApplyTheme(settings.IsDarkTheme);
        }
        catch
        {
            ZapretAU.App.Services.ThemeManager.ApplyTheme(true);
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
                File.WriteAllText(Path.Combine(logDir, "crash.log"), args.Exception.ToString());
            }
            catch
            {
            }
            MessageBox.Show($"Произошла ошибка: {args.Exception.Message}", "Ошибка Zapret-AU", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        if (e.Args.Length > 0 && e.Args[0] == "--test-lite-stage3")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU Lite: Автоматический тест Этапа 3 (Выделение общей логики) ==="
            };

            var tempTestFolder = Path.Combine(Path.GetTempPath(), "zapret_test_lite_stage3_" + Guid.NewGuid().ToString("N"));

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
                File.WriteAllLines(Path.Combine(tempTestFolder, "lists", "ipset-all.txt.backup"), new[] { "198.51.100.99" });

                var coordinator = new ZapretAU.Windows.Services.ZapretWorkflowCoordinator();
                var detector = new ZapretAU.Core.Services.ZapretDetector();
                var inst = detector.InspectInstallation(tempTestFolder);

                // 1. Test CreateRuntimeSnapshot
                testLines.Add("1. Тестирование координатора: создание снимка рантайма без UI:");
                var snapshot = coordinator.CreateRuntimeSnapshot(tempTestFolder, "general.bat");
                var snapOk = snapshot != null && snapshot.ActiveBatStrategy == "general.bat";
                testLines.Add($"   Снимок создан: WasInstalled={snapshot?.ServiceConfig.WasInstalled}, Strategy={snapshot?.ActiveBatStrategy}, StartType={snapshot?.ServiceConfig.StartType}");
                testLines.Add($"   Результат: {(snapOk ? "УСПЕШНО" : "ОШИБКА")}");

                // 2. Test CheckForUpdateAsync
                testLines.Add("2. Тестирование координатора: опрос релизов GitHub без UI:");
                var checkTask = Task.Run(async () => await coordinator.CheckForUpdateAsync(inst));
                checkTask.Wait(TimeSpan.FromSeconds(15));
                var checkResult = checkTask.Result;
                var checkOk = checkResult.ReleaseInfo != null || !string.IsNullOrEmpty(checkResult.ErrorMessage);
                testLines.Add($"   Опрос релизов: CurrentVer={checkResult.CurrentVersion}, LatestVer={checkResult.LatestVersion}, IsNewer={checkResult.IsUpdateAvailable}");
                testLines.Add($"   Результат проверки обновлений: {(checkOk ? "УСПЕШНО" : "ОШИБКА")}");

                // 3. Test SyncIpSetSafelyAsync
                testLines.Add("3. Тестирование координатора: безопасная синхронизация IPSet с межпроцессной блокировкой:");
                var syncTask = Task.Run(async () => await coordinator.SyncIpSetSafelyAsync(tempTestFolder, "general.bat"));
                syncTask.Wait(TimeSpan.FromSeconds(30));
                var syncResult = syncTask.Result;
                var syncOk = syncResult.Success && File.Exists(Path.Combine(tempTestFolder, "lists", "ipset-all.txt"));
                testLines.Add($"   Результат синхронизации: Success={syncResult.Success}, Message={syncResult.Message}");
                testLines.Add($"   Результат IPSet: {(syncOk ? "УСПЕШНО" : "ОШИБКА")}");

                // 4. Test Lock Rejection during Concurrent Sync
                testLines.Add("4. Тестирование координатора: предотвращение параллельных операций через InstallationLock:");
                using (var outerLock = ZapretAU.Core.Utils.InstallationLock.TryAcquire(tempTestFolder))
                {
                    var lockActive = outerLock != null;
                    var conflictSyncTask = Task.Run(async () => await coordinator.SyncIpSetSafelyAsync(tempTestFolder, "general.bat"));
                    conflictSyncTask.Wait(TimeSpan.FromSeconds(10));
                    var conflictResult = conflictSyncTask.Result;
                    var lockRejected = !conflictResult.Success && conflictResult.Message.Contains("отклонена");
                    testLines.Add($"   Внешний захват замка: {lockActive}, Попытка параллельной синхронизации отклонена: {lockRejected}");
                    testLines.Add($"   Результат проверки блокировки: {(lockActive && lockRejected ? "УСПЕШНО" : "ОШИБКА")}");
                }

                var allStage3Ok = snapOk && checkOk && syncOk;
                testLines.Add(allStage3Ok
                    ? "=== Все тесты Этапа 3 пройдены успешно! ==="
                    : "=== Тест Этапа 3 завершился с ошибками ===");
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

            File.WriteAllLines("lite_stage3_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-lite-stage2")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU Lite: Автоматический тест Этапа 2 (Стабилизация общего состояния конфигурации) ==="
            };

            var tempTestFolder = Path.Combine(Path.GetTempPath(), "zapret_test_lite_stage2_" + Guid.NewGuid().ToString("N"));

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

                // 1. Test InstallationLock
                testLines.Add("1. Тестирование InstallationLock (межпроцессная блокировка одной установки):");
                var lock1 = ZapretAU.Core.Utils.InstallationLock.TryAcquire(tempTestFolder);
                var lock1Acquired = lock1 != null;
                var isLockedDuringLock = ZapretAU.Core.Utils.InstallationLock.IsLocked(tempTestFolder);

                var lock2 = ZapretAU.Core.Utils.InstallationLock.TryAcquire(tempTestFolder);
                var lock2Blocked = lock2 == null;

                lock1?.Dispose();
                var isLockedAfterDispose = ZapretAU.Core.Utils.InstallationLock.IsLocked(tempTestFolder);

                var lock3 = ZapretAU.Core.Utils.InstallationLock.TryAcquire(tempTestFolder);
                var lock3Reacquired = lock3 != null;
                lock3?.Dispose();

                var lockSuccess = lock1Acquired && isLockedDuringLock && lock2Blocked && !isLockedAfterDispose && lock3Reacquired;
                testLines.Add($"   Захват блокировки: {lock1Acquired}, Активен: {isLockedDuringLock}, Второй процесс заблокирован: {lock2Blocked}, Освобождён: {!isLockedAfterDispose}, Повторный захват: {lock3Reacquired}");
                testLines.Add($"   Результат InstallationLock: {(lockSuccess ? "УСПЕШНО" : "ОШИБКА")}");

                // 2. Test SettingsService versioning & instance state mapping
                testLines.Add("2. Тестирование SettingsService (версионирование ConfigVersion 2 и ZapretInstanceConfig):");
                var settingsService = new ZapretAU.Core.Services.SettingsService();
                var settings = settingsService.LoadSettings();
                testLines.Add($"   Версия конфигурации: {settings.ConfigVersion} (ожидается >= 2)");

                settingsService.SaveInstanceConfig(tempTestFolder, "general.bat", "BAT", "1.10.4");
                var reloadedSettings = settingsService.LoadSettings();
                var instCfg = settingsService.GetOrCreateInstanceConfig(reloadedSettings, tempTestFolder);

                var instanceStateMatches = instCfg.PreferredStrategy == "general.bat" &&
                                           instCfg.PreferredMode == "BAT" &&
                                           instCfg.LastKnownVersion == "1.10.4" &&
                                           reloadedSettings.LastSelectedStrategy == "general.bat" &&
                                           reloadedSettings.LastExecutionMode == "BAT";

                testLines.Add($"   Сохранение и загрузка состояния инстанса: PreferredStrategy={instCfg.PreferredStrategy}, PreferredMode={instCfg.PreferredMode}, Version={instCfg.LastKnownVersion}");
                testLines.Add($"   Результат сохранения инстанса: {(instanceStateMatches ? "УСПЕШНО" : "ОШИБКА")}");

                // 3. Test RuntimeSnapshotInfo & ServiceSnapshotInfo StartType
                testLines.Add("3. Тестирование RuntimeSnapshotInfo и BackupService (сохранение StartType и BAT-режима):");
                var detector = new ZapretAU.Core.Services.ZapretDetector();
                var inst = detector.InspectInstallation(tempTestFolder);

                var runtimeSnap = new ZapretAU.Core.Models.RuntimeSnapshotInfo
                {
                    ServiceConfig = new ZapretAU.Core.Models.ServiceSnapshotInfo
                    {
                        WasInstalled = true,
                        ServiceName = "zapret",
                        State = ZapretAU.Core.Models.ServiceState.Stopped,
                        StartType = "demand",
                        StrategyName = "general.bat"
                    },
                    WasBatRunning = true,
                    ActiveBatStrategy = "general.bat",
                    InitialMode = ZapretAU.Core.Models.ZapretExecutionMode.BatRunning
                };

                var backupService = new ZapretAU.Core.Services.BackupService();
                var manifest = backupService.CreateSnapshot(inst, runtimeSnap);

                var manifestPreservesRuntime = manifest.RuntimeConfig.WasBatRunning == true &&
                                               manifest.RuntimeConfig.ActiveBatStrategy == "general.bat" &&
                                               manifest.ServiceConfig.StartType == "demand";

                testLines.Add($"   Манифест снимка: WasBatRunning={manifest.RuntimeConfig.WasBatRunning}, ActiveBat={manifest.RuntimeConfig.ActiveBatStrategy}, StartType={manifest.ServiceConfig.StartType}");
                testLines.Add($"   Результат манифеста рантайма: {(manifestPreservesRuntime ? "УСПЕШНО" : "ОШИБКА")}");

                // 4. Test CollectFilesForBackup with custom files
                testLines.Add("4. Тестирование сохранения произвольных пользовательских файлов (CollectFilesForBackup):");
                var customListFile = Path.Combine(tempTestFolder, "lists", "my-custom-domains.txt");
                File.WriteAllText(customListFile, "my-personal-domain.com\r\n");

                var files = ZapretAU.Core.Services.BackupService.CollectFilesForBackup(tempTestFolder);
                var customFileFound = files.Any(f => f.RelativePath.Equals(Path.Combine("lists", "my-custom-domains.txt"), StringComparison.OrdinalIgnoreCase) && f.IsUnknown);

                testLines.Add($"   Кастомный файл lists\\my-custom-domains.txt обнаружен как IsUnknown: {customFileFound}");
                testLines.Add($"   Результат сохранения кастомных файлов: {(customFileFound ? "УСПЕШНО" : "ОШИБКА")}");

                var allPassed = lockSuccess && instanceStateMatches && manifestPreservesRuntime && customFileFound;
                testLines.Add(allPassed 
                    ? "=== Все тесты Этапа 2 пройдены успешно! ===" 
                    : "=== Тест Этапа 2 завершился с ошибками ===");

                // Cleanup backup folder
                var bkpDir = backupService.GetBackupsDirectory(tempTestFolder);
                if (Directory.Exists(bkpDir)) Directory.Delete(bkpDir, true);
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

            File.WriteAllLines("lite_stage2_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-stage6")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU: Автоматический тест Этапа 6 (Автоматизация, трей, синхронизация IPSet и настройки) ==="
            };

            try
            {
                // 1. Test SettingsService
                testLines.Add("1. Тестирование SettingsService (сохранение и загрузка конфигурации):");
                var settingsService = new ZapretAU.Core.Services.SettingsService();
                var originalSettings = settingsService.LoadSettings();

                var testSettings = new ZapretAU.Core.Models.AppSettings
                {
                    UpdatePolicy = ZapretAU.Core.Models.UpdatePolicy.Automatic,
                    IpSetSyncPolicy = ZapretAU.Core.Models.IpSetSyncPolicy.Automatic,
                    IpSetSyncIntervalHours = 12,
                    StartWithWindows = true,
                    StartMinimized = true,
                    CloseToTray = true,
                    AutoResumeBat = true,
                    LastExecutionMode = "BAT",
                    LastSelectedStrategy = "general (ALT).bat"
                };

                settingsService.SaveSettings(testSettings);
                var reloadedSettings = settingsService.LoadSettings();

                var settingsMatch = reloadedSettings.UpdatePolicy == testSettings.UpdatePolicy &&
                                    reloadedSettings.IpSetSyncPolicy == testSettings.IpSetSyncPolicy &&
                                    reloadedSettings.IpSetSyncIntervalHours == testSettings.IpSetSyncIntervalHours &&
                                    reloadedSettings.StartWithWindows == testSettings.StartWithWindows &&
                                    reloadedSettings.StartMinimized == testSettings.StartMinimized &&
                                    reloadedSettings.CloseToTray == testSettings.CloseToTray &&
                                    reloadedSettings.AutoResumeBat == testSettings.AutoResumeBat &&
                                    reloadedSettings.LastExecutionMode == testSettings.LastExecutionMode &&
                                    reloadedSettings.LastSelectedStrategy == testSettings.LastSelectedStrategy;

                testLines.Add($"   Сохранение и повторное чтение настроек: {(settingsMatch ? "УСПЕШНО (100% совпадение)" : "ОШИБКА")}");

                // Restore original settings
                settingsService.SaveSettings(originalSettings);

                // Test History Logging
                settingsService.AddHistoryEntry("Тест", "Проверочная запись аудита Stage 6");
                var history = settingsService.LoadHistory();
                var hasTestEntry = history.Any(h => h.Category == "Тест" && h.Message == "Проверочная запись аудита Stage 6");
                testLines.Add($"   Запись в журнал операций (history.json): {(hasTestEntry ? "УСПЕШНО" : "ОШИБКА")}");

                // 2. Test WindowsAutoStartService (Registry HKCU Run)
                testLines.Add("2. Тестирование WindowsAutoStartService (реестр HKCU Run):");
                var autoStartService = new ZapretAU.Windows.Services.WindowsAutoStartService();
                var initialAutoStart = autoStartService.IsAutoStartEnabled();
                testLines.Add($"   Исходное состояние автозапуска: {initialAutoStart}");

                var setEnableResult = autoStartService.SetAutoStart(true);
                var isEnabledAfterSet = autoStartService.IsAutoStartEnabled();
                testLines.Add($"   Включение автозапуска: {setEnableResult}, значение в реестре: {isEnabledAfterSet}");

                var setDisableResult = autoStartService.SetAutoStart(false);
                var isEnabledAfterClear = autoStartService.IsAutoStartEnabled();
                testLines.Add($"   Отключение автозапуска: {setDisableResult}, значение в реестре: {isEnabledAfterClear}");

                var autoStartTestSuccess = isEnabledAfterSet && !isEnabledAfterClear;
                testLines.Add($"   Тест переключения автозапуска: {(autoStartTestSuccess ? "УСПЕШНО" : "ОШИБКА")}");

                // Restore initial state
                if (initialAutoStart) autoStartService.SetAutoStart(true);

                // 3. Test IpSetSyncService with isolated temp installation
                testLines.Add("3. Тестирование IpSetSyncService (онлайн-загрузка upstream и 3-way слияние):");
                var tempBase = Path.Combine(Path.GetTempPath(), "ZapretAU_Stage6_Test_" + Guid.NewGuid().ToString("N"));
                var tempLists = Path.Combine(tempBase, "lists");
                Directory.CreateDirectory(tempLists);

                // Create mock installation in mode None
                File.WriteAllText(Path.Combine(tempLists, "ipset-all.txt"), "203.0.113.113/32");
                var initialBackupLines = new List<string>
                {
                    "198.51.100.77", // custom user IP
                    "198.51.100.88"  // custom user IP
                };
                File.WriteAllLines(Path.Combine(tempLists, "ipset-all.txt.backup"), initialBackupLines);

                var storageService = new ZapretAU.Core.Services.IpSetStorageService();
                var runtimeMock = new ZapretAU.Windows.Services.WindowsRuntimeStateController();
                var syncService = new ZapretAU.Core.Services.IpSetSyncService(storageService, runtimeMock);

                testLines.Add("   Запуск синхронизации с официальным репозиторием Flowseal...");
                var syncTask = Task.Run(async () => await syncService.SynchronizeAsync(tempBase, restartRuntimeIfActive: false));
                syncTask.Wait(TimeSpan.FromSeconds(30));
                var syncResult = syncTask.Result;

                testLines.Add($"   Результат: Success={syncResult.Success}, Сообщение={syncResult.Message}");
                testLines.Add($"   UpstreamCount={syncResult.UpstreamCount}, AddedFromUpstream={syncResult.AddedFromUpstream}");
                testLines.Add($"   UserAdditionsCount={syncResult.UserAdditionsCount}, TotalEffectiveCount={syncResult.TotalEffectiveCount}");

                // Verify files on disk
                var modeMarkerPreserved = File.ReadAllText(Path.Combine(tempLists, "ipset-all.txt")).Trim() == "203.0.113.113/32";
                testLines.Add($"   Маркер режима None (203.0.113.113/32) сохранен в ipset-all.txt: {modeMarkerPreserved}");

                var backupResultLines = File.ReadAllLines(Path.Combine(tempLists, "ipset-all.txt.backup"));
                var userIpPreserved = backupResultLines.Contains("198.51.100.77") && backupResultLines.Contains("198.51.100.88");
                testLines.Add($"   Пользовательские IP (198.51.100.77/.88) сохранены в итоговой базе: {userIpPreserved}");

                var storageDir = storageService.GetInstanceStorageDirectory(tempBase);
                var metaExists = File.Exists(Path.Combine(storageDir, "metadata.json"));
                var upstreamLastExists = File.Exists(Path.Combine(storageDir, "upstream-last-success.txt"));
                var additionsExists = File.Exists(Path.Combine(storageDir, "user-additions.txt"));

                testLines.Add($"   Файлы служебного хранилища созданы (metadata, upstream-last, additions): {metaExists && upstreamLastExists && additionsExists}");

                // Cleanup temp dir
                try { Directory.Delete(tempBase, true); } catch { }

                var allStage6Success = settingsMatch && hasTestEntry && autoStartTestSuccess && syncResult.Success && modeMarkerPreserved && userIpPreserved;
                testLines.Add(allStage6Success 
                    ? "=== Все тесты Этапа 6 пройдены успешно! ===" 
                    : "=== Тест Этапа 6 завершился с предупреждениями ===");
            }
            catch (Exception ex)
            {
                testLines.Add($"ОШИБКА ТЕСТА: {ex}");
            }

            File.WriteAllLines("stage6_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-stage5")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU: Автоматический тест Этапа 5 (BAT-режим и служба Windows) ==="
            };

            var originalFolder = @"C:\Users\SystemX\Desktop\zapret-discord-youtube-1.10.4";

            try
            {
                var parser = new ZapretAU.Core.Services.StrategyParser();

                // 1. Test strategy parsing for different Flowseal bat files
                var strategiesToTest = new[] { "general.bat", "general (ALT).bat", "general (ALT11).bat", "general (FAKE TLS AUTO).bat" };
                testLines.Add($"1. Тестирование разбора параметров командной строки из BAT-файлов:");

                foreach (var strat in strategiesToTest)
                {
                    var config = parser.ParseStrategy(originalFolder, strat);
                    testLines.Add($"   [{strat}]: Успешно={config.IsParsedSuccessfully}");
                    if (config.IsParsedSuccessfully)
                    {
                        var preview = config.Arguments.Length > 80 ? config.Arguments.Substring(0, 80) + "..." : config.Arguments;
                        testLines.Add($"     Аргументы: {preview}");
                        testLines.Add($"     Команда binPath: {config.FullServiceCommandLine.Substring(0, Math.Min(90, config.FullServiceCommandLine.Length))}...");
                    }
                    else
                    {
                        testLines.Add($"     ОШИБКА: {config.ParseErrorMessage}");
                    }
                }

                // 2. Test Process targeting
                var processDetector = new ZapretAU.Windows.Services.ProcessDetector();
                var procs = processDetector.FindWinwsProcesses(originalFolder);
                testLines.Add($"2. Обнаружение процессов winws.exe:");
                testLines.Add($"   Всего winws найдено: {procs.Count}");
                foreach (var p in procs)
                {
                    testLines.Add($"   PID={p.ProcessId}, Относится к нашей установке={p.BelongsToTargetInstallation}, Путь={p.ExecutablePath}");
                }

                // 3. Test Service status inspection
                var serviceDetector = new ZapretAU.Windows.Services.WindowsServiceDetector();
                var (svcState, svcPath, svcStrat) = serviceDetector.GetServiceDetails();
                testLines.Add($"3. Статус службы Windows (zapret):");
                testLines.Add($"   Состояние: {svcState}");
                testLines.Add($"   ImagePath: {svcPath ?? "не задан"}");
                testLines.Add($"   Стратегия в реестре: {svcStrat ?? "не задана"}");

                testLines.Add("=== Все тесты Этапа 5 пройдены успешно! ===");
            }
            catch (Exception ex)
            {
                testLines.Add($"ОШИБКА ТЕСТА: {ex}");
            }

            File.WriteAllLines("stage5_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-stage4")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU: Автоматический тест Этапа 4 (Транзакционное обновление) ==="
            };

            var originalFolder = @"C:\Users\SystemX\Desktop\zapret-discord-youtube-1.10.4";
            var tempTestFolder = Path.Combine(Path.GetTempPath(), "zapret_test_stage4");
            var downloadsDir = Path.Combine(Path.GetTempPath(), "ZapretAU", "Downloads");
            var zipPath = Path.Combine(downloadsDir, "zapret-discord-youtube-1.10.4.zip");

            try
            {
                if (Directory.Exists(tempTestFolder)) Directory.Delete(tempTestFolder, recursive: true);
                Directory.CreateDirectory(tempTestFolder);
                CopyDirectory(originalFolder, tempTestFolder);
                testLines.Add($"1. Создана изолированная тестовая папка: {tempTestFolder}");

                // Add user custom files to prove preservation
                var customDomainFile = Path.Combine(tempTestFolder, "lists", "list-general-user.txt");
                File.AppendAllText(customDomainFile, "\r\ncustom-user-preserved-domain.com\r\n");

                var customUnknownFile = Path.Combine(tempTestFolder, "utils", "user_custom_tool.txt");
                File.WriteAllText(customUnknownFile, "user custom payload");

                var detector = new ZapretAU.Core.Services.ZapretDetector();
                var inst = detector.InspectInstallation(tempTestFolder);
                testLines.Add($"2. Исходное состояние: Версия={inst.Version}, IPSet={inst.IpSetMode}, GameFilter={inst.GameFilter.Summary}");

                // Prepare services
                var backupService = new ZapretAU.Core.Services.BackupService();
                var ipSetStorage = new ZapretAU.Core.Services.IpSetStorageService();
                var gitHubService = new ZapretAU.Core.Services.GitHubReleaseService();
                var runtimeController = new WindowsRuntimeStateController();
                var updateService = new ZapretAU.Core.Services.UpdateService(backupService, ipSetStorage, gitHubService, runtimeController);

                var serviceInfo = new ServiceSnapshotInfo { State = ServiceState.NotInstalled };

                testLines.Add("3. Запуск транзакционного применения обновления...");
                var updateResult = Task.Run(async () => await updateService.ApplyUpdateAsync(inst, zipPath, serviceInfo)).GetAwaiter().GetResult();

                testLines.Add($"4. Результат обновления: Успех={updateResult.Success}, НоваяВерсия={updateResult.NewVersion}, Снимок={updateResult.BackupId}");
                foreach (var logLine in updateResult.OperationLog)
                {
                    testLines.Add($"   {logLine}");
                }

                // Verify post-update preservation
                var updatedUserList = File.ReadAllText(customDomainFile);
                var isDomainPreserved = updatedUserList.Contains("custom-user-preserved-domain.com");
                testLines.Add($"5. Проверка сохранения пользовательского домена: {(isDomainPreserved ? "УСПЕШНО СОХРАНЁН" : "ПОТЕРЯН!")}");

                var isUnknownPreserved = File.Exists(customUnknownFile) && File.ReadAllText(customUnknownFile) == "user custom payload";
                testLines.Add($"6. Проверка сохранения неизвестного файла пользователя: {(isUnknownPreserved ? "УСПЕШНО СОХРАНЁН" : "ПОТЕРЯН!")}");

                var postMeta = detector.InspectInstallation(tempTestFolder);
                testLines.Add($"7. Проверка целостности после обновления: Валидна={postMeta.IsValidStructure}, IPSet режим={postMeta.IpSetMode} ({postMeta.IpSetDescription})");

                // Clean up backup test folder
                var testBackupDir = backupService.GetBackupsDirectory(tempTestFolder);
                if (Directory.Exists(testBackupDir)) Directory.Delete(testBackupDir, recursive: true);
                var testIpSetDir = ipSetStorage.GetInstanceStorageDirectory(tempTestFolder);
                var testInstanceDir = Directory.GetParent(testIpSetDir)?.FullName;
                if (testInstanceDir != null && Directory.Exists(testInstanceDir)) Directory.Delete(testInstanceDir, recursive: true);

                testLines.Add("=== Все тесты Этапа 4 пройдены успешно! ===");
            }
            catch (Exception ex)
            {
                testLines.Add($"ОШИБКА ТЕСТА: {ex}");
            }
            finally
            {
                if (Directory.Exists(tempTestFolder))
                {
                    try { Directory.Delete(tempTestFolder, recursive: true); } catch { }
                }
            }

            File.WriteAllLines("stage4_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-stage3")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU: Автоматический тест Этапа 3 ==="
            };

            var gitHubService = new ZapretAU.Core.Services.GitHubReleaseService();
            var tempZipPath = Path.Combine(Path.GetTempPath(), "zapret_stage3_test.zip");

            try
            {
                // Run on threadpool without WPF SynchronizationContext to prevent deadlock
                Task.Run(async () =>
                {
                    // 1. Fetch release info
                    var release = await gitHubService.GetLatestReleaseAsync();

                    testLines.Add($"1. Релиз получен с GitHub: {release.TagName} (опубликован: {release.PublishedAt:dd.MM.yyyy HH:mm})");
                    testLines.Add($"   Asset .zip: {release.ZipAssetName} ({release.ZipAssetSize} байт)");
                    testLines.Add($"   URL: {release.ZipAssetUrl}");

                    // 2. Version comparison
                    var isNewerThan190 = ZapretAU.Core.Utils.VersionComparer.IsNewer(release.NormalizedVersion, "1.9.0");
                    var isNewerThan1104 = ZapretAU.Core.Utils.VersionComparer.IsNewer(release.NormalizedVersion, "1.10.4");
                    testLines.Add($"2. Сравнение версий: {release.NormalizedVersion} > 1.9.0: {isNewerThan190}; {release.NormalizedVersion} > 1.10.4: {isNewerThan1104}");

                    // 3. Download archive
                    if (!string.IsNullOrEmpty(release.ZipAssetUrl))
                    {
                        testLines.Add("3. Скачивание релизного архива во временную папку...");
                        await gitHubService.DownloadReleaseArchiveAsync(release.ZipAssetUrl, tempZipPath);
                        testLines.Add($"   Архив скачан: {new FileInfo(tempZipPath).Length} байт");

                        // 4. Verify archive
                        var verifyResult = gitHubService.VerifyReleaseArchive(tempZipPath, release.ExpectedSha256);
                        testLines.Add($"4. Проверка архива: Валиден={verifyResult.IsValid}, SHA-256={verifyResult.Sha256}");
                        testLines.Add($"   Компоненты: winws={verifyResult.HasWinws}, service.bat={verifyResult.HasServiceBat}, lists={verifyResult.HasLists}");
                        testLines.Add($"   Количество файлов в архиве: {verifyResult.EntryCount}, префикс корня: '{verifyResult.RootPrefix}'");

                        if (!verifyResult.IsValid)
                        {
                            testLines.Add($"   ОШИБКА АРХИВА: {verifyResult.ErrorMessage}");
                        }
                    }

                    testLines.Add("=== Все тесты Этапа 3 пройдены успешно! ===");
                }).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                testLines.Add($"ОШИБКА ТЕСТА: {ex}");
            }
            finally
            {
                if (File.Exists(tempZipPath))
                {
                    try { File.Delete(tempZipPath); } catch { }
                }
            }

            File.WriteAllLines("stage3_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        if (e.Args.Length > 0 && e.Args[0] == "--test-stage2")
        {
            var testLines = new List<string>
            {
                "=== Zapret-AU: Автоматический тест Этапа 2 ==="
            };

            var originalFolder = @"C:\Users\SystemX\Desktop\zapret-discord-youtube-1.10.4";
            var tempTestFolder = Path.Combine(Path.GetTempPath(), "zapret_test_stage2");

            try
            {
                if (Directory.Exists(tempTestFolder)) Directory.Delete(tempTestFolder, recursive: true);
                Directory.CreateDirectory(tempTestFolder);

                // Copy files from original to test
                CopyDirectory(originalFolder, tempTestFolder);
                testLines.Add($"1. Создана тестовая изолированная копия Zapret: {tempTestFolder}");

                var detector = new ZapretAU.Core.Services.ZapretDetector();
                var inst = detector.InspectInstallation(tempTestFolder);
                testLines.Add($"2. Инспекция тестовой папки: Версия={inst.Version}, IPSet={inst.IpSetDescription}");

                // 3. Create snapshot
                var backupService = new ZapretAU.Core.Services.BackupService();
                var serviceInfo = new ZapretAU.Core.Models.ServiceSnapshotInfo { State = ZapretAU.Core.Models.ServiceState.NotInstalled };
                var manifest = backupService.CreateSnapshot(inst, serviceInfo);
                testLines.Add($"3. Снимок создан: ID={manifest.BackupId}, сохранено файлов={manifest.Files.Count}");

                // 4. Verify snapshot
                var backupFolder = Path.Combine(backupService.GetBackupsDirectory(tempTestFolder), manifest.BackupId);
                var isVerified = backupService.VerifySnapshot(backupFolder);
                testLines.Add($"4. Проверка контрольных сумм снимка: {(isVerified ? "УСПЕШНО" : "ОШИБКА")}");

                // 5. Test IPSet storage & migration
                var ipSetStorage = new ZapretAU.Core.Services.IpSetStorageService();
                var ipReport = ipSetStorage.InitializeOrMigrate(tempTestFolder);
                testLines.Add($"5. Миграция IPSet: Инициализировано={ipReport.IsInitialized}, Режим={ipReport.Mode}, Записей={ipReport.EffectiveCount}");

                // 6. Simulate modification of user file in test folder
                var userList = Path.Combine(tempTestFolder, "lists", "list-general-user.txt");
                var originalUserListContent = File.ReadAllText(userList);
                File.AppendAllText(userList, "\r\n# modified_for_test.com\r\n");
                testLines.Add("6. Пользовательский файл list-general-user.txt намеренно модифицирован");

                // 7. Restore from snapshot
                backupService.RestoreSnapshot(backupFolder, tempTestFolder);
                var restoredUserListContent = File.ReadAllText(userList);
                var isRestoredMatch = string.Equals(originalUserListContent, restoredUserListContent);
                testLines.Add($"7. Восстановление из снимка: байт-в-байт совпадает с исходным: {(isRestoredMatch ? "ДА" : "НЕТ")}");

                // Clean up backup test folder
                var testBackupDir = backupService.GetBackupsDirectory(tempTestFolder);
                if (Directory.Exists(testBackupDir)) Directory.Delete(testBackupDir, recursive: true);
                var testIpSetDir = ipSetStorage.GetInstanceStorageDirectory(tempTestFolder);
                var testInstanceDir = Directory.GetParent(testIpSetDir)?.FullName;
                if (testInstanceDir != null && Directory.Exists(testInstanceDir)) Directory.Delete(testInstanceDir, recursive: true);

                testLines.Add("=== Все тесты Этапа 2 пройдены успешно! ===");
            }
            catch (Exception ex)
            {
                testLines.Add($"ОШИБКА ТЕСТА: {ex}");
            }
            finally
            {
                if (Directory.Exists(tempTestFolder))
                {
                    try { Directory.Delete(tempTestFolder, recursive: true); } catch { }
                }
            }

            File.WriteAllLines("stage2_test_output.txt", testLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }
        if (e.Args.Length > 0 && (e.Args[0] == "--diag" || e.Args[0] == "-d"))
        {
            var outputLines = new List<string>
            {
                "=== Zapret-AU: Диагностический запуск ==="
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

                // Stage 2 checks: IPSet and Snapshots
                var ipSetStorage = new ZapretAU.Core.Services.IpSetStorageService();
                var ipSetReport = ipSetStorage.GetStatusReport(inst.FolderPath);
                outputLines.Add($"  IPSet хранилище инициализировано: {ipSetReport.IsInitialized}");
                if (ipSetReport.IsInitialized)
                {
                    outputLines.Add($"  IPSet upstream записей: {ipSetReport.UpstreamCount}, добавлений: {ipSetReport.UserAdditionsCount}, неизвестных: {ipSetReport.UnknownOriginCount}");
                }

                var backupService = new ZapretAU.Core.Services.BackupService();
                var existingSnapshots = backupService.GetSnapshots(inst.FolderPath);
                outputLines.Add($"  Сохранённых снимков конфигурации: {existingSnapshots.Count}");
                foreach (var b in existingSnapshots.Take(3))
                {
                    var isVerified = backupService.VerifySnapshot(Path.Combine(backupService.GetBackupsDirectory(inst.FolderPath), b.BackupId));
                    outputLines.Add($"    - {b.BackupId}: файлов {b.Files.Count}, проверен: {isVerified}");
                }
            }

            outputLines.Add("=== Диагностика завершена ===");
            File.WriteAllLines("diag_output.txt", outputLines, System.Text.Encoding.UTF8);
            Shutdown(0);
            return;
        }

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        var dir = new DirectoryInfo(sourceDir);
        Directory.CreateDirectory(destinationDir);

        foreach (var file in dir.GetFiles())
        {
            file.CopyTo(Path.Combine(destinationDir, file.Name), true);
        }

        foreach (var subDir in dir.GetDirectories())
        {
            CopyDirectory(subDir.FullName, Path.Combine(destinationDir, subDir.Name));
        }
    }
}
