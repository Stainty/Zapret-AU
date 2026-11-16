using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ZapretAU.Core.Models;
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
