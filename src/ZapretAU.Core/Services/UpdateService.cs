using System.IO.Compression;
using ZapretAU.Core.Interfaces;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class UpdateService
{
    private readonly BackupService _backupService;
    private readonly IpSetStorageService _ipSetStorageService;
    private readonly GitHubReleaseService _gitHubService;
    private readonly IRuntimeStateController _runtimeController;
    private readonly ZapretDetector _detector = new();

    private const string MarkerNone = "203.0.113.113/32";

    public UpdateService(
        BackupService backupService,
        IpSetStorageService ipSetStorageService,
        GitHubReleaseService gitHubService,
        IRuntimeStateController runtimeController)
    {
        _backupService = backupService;
        _ipSetStorageService = ipSetStorageService;
        _gitHubService = gitHubService;
        _runtimeController = runtimeController;
    }

    public Task<UpdateResult> ApplyUpdateAsync(
        ZapretInstallation installation,
        string zipArchiveFilePath,
        ServiceSnapshotInfo serviceInfo,
        IProgress<UpdateProgressInfo>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var runtimeSnapshot = new RuntimeSnapshotInfo
        {
            ServiceConfig = serviceInfo,
            WasBatRunning = false,
            ActiveBatStrategy = installation.SelectedStrategy,
            InitialMode = serviceInfo.WasInstalled
                ? (serviceInfo.State == ServiceState.Running ? ZapretExecutionMode.ServiceRunning : ZapretExecutionMode.ServiceStopped)
                : ZapretExecutionMode.NotRunning
        };

        return ApplyUpdateAsync(installation, zipArchiveFilePath, runtimeSnapshot, progress, cancellationToken);
    }

    public async Task<UpdateResult> ApplyUpdateAsync(
        ZapretInstallation installation,
        string zipArchiveFilePath,
        RuntimeSnapshotInfo runtimeSnapshot,
        IProgress<UpdateProgressInfo>? progress = null,
        CancellationToken cancellationToken = default,
        bool forceFullReplacement = false)
    {
        await Task.Yield();

        var result = new UpdateResult
        {
            PreviousVersion = installation.Version
        };

        void Log(string message, UpdateStep step, double pct)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
            result.OperationLog.Add(line);
            progress?.Report(new UpdateProgressInfo
            {
                Step = step,
                StepDescription = message,
                Percentage = pct
            });
        }

        string? backupFolder = null;
        string? stagingFolder = null;

        using var installLock = InstallationLock.TryAcquire(installation.FolderPath);
        if (installLock == null)
        {
            result.Success = false;
            result.ErrorMessage = "Операция обновления уже выполняется другим процессом Zapret-AU для этой папки.";
            Log(result.ErrorMessage, UpdateStep.Failed, 100);
            return result;
        }

        var serviceInfo = runtimeSnapshot.ServiceConfig;

        try
        {
            // 1. Check prerequisites
            Log("Проверка предварительных условий и архива...", UpdateStep.CheckPrerequisites, 5);
            var archiveVerification = _gitHubService.VerifyReleaseArchive(zipArchiveFilePath, allowStructureMismatch: forceFullReplacement);
            if (!archiveVerification.IsValid)
            {
                if (archiveVerification.IsStructureMismatch)
                {
                    result.RequiresFullReplacementPrompt = true;
                }
                throw new InvalidOperationException($"Релизный архив не прошёл проверку: {archiveVerification.ErrorMessage}");
            }

            if (!Directory.Exists(installation.FolderPath))
            {
                throw new DirectoryNotFoundException($"Папка установки не найдена: {installation.FolderPath}");
            }

            // 2. Create Pre-Update Snapshot
            Log("Создание контрольного снимка перед обновлением...", UpdateStep.CreateBackup, 15);
            var manifest = _backupService.CreateSnapshot(installation, runtimeSnapshot);
            result.BackupId = manifest.BackupId;
            backupFolder = Path.Combine(_backupService.GetBackupsDirectory(installation.FolderPath), manifest.BackupId);
            Log($"Снимок успешно создан: {manifest.BackupId} ({manifest.Files.Count} файлов)", UpdateStep.CreateBackup, 25);

            // 3. Prepare Staging
            Log("Распаковка новой версии в промежуточную папку (staging)...", UpdateStep.PrepareStaging, 35);
            stagingFolder = Path.Combine(Path.GetTempPath(), "ZapretAU", "Staging", $"staging_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(stagingFolder);

            ExtractZipWithPrefixStripping(zipArchiveFilePath, stagingFolder, archiveVerification.RootPrefix);

            // Extract new version number from staging's service.bat
            var stagingServiceBat = Path.Combine(stagingFolder, "service.bat");
            if (File.Exists(stagingServiceBat))
            {
                var newVer = _detector.InspectInstallation(stagingFolder).Version;
                result.NewVersion = newVer;
            }

            if (!forceFullReplacement)
            {
                // 4. Preserve User Data
                Log("Наложение защищённых и пользовательских файлов на новую версию...", UpdateStep.PreserveUserData, 50);
                PreserveUserDataInStaging(installation.FolderPath, stagingFolder);

                // 5. Prepare IPSet
                Log("Синхронизация IPSet: объединение официальной базы и пользовательского слоя...", UpdateStep.PrepareIpSet, 65);
                PrepareIpSetInStaging(installation.FolderPath, stagingFolder);
            }
            else
            {
                Log("Режим полной замены: перенос старых настроек и списков пропущен.", UpdateStep.PreserveUserData, 60);
            }

            // 6. Stop Running Processes
            Log("Остановка работающих экземпляров Zapret...", UpdateStep.StopRunningProcesses, 75);
            if (serviceInfo.State == ServiceState.Running)
            {
                Log("Остановка службы Windows zapret...", UpdateStep.StopRunningProcesses, 77);
                _runtimeController.StopService(timeoutSeconds: 10);
            }
            _runtimeController.StopProcesses(installation.FolderPath, timeoutSeconds: 5);

            // 7. Apply Files
            if (forceFullReplacement)
            {
                Log("Полная очистка старых файлов и установка новой версии...", UpdateStep.ApplyFiles, 82);
                ClearDirectoryContent(installation.FolderPath, msg => Log(msg, UpdateStep.ApplyFiles, 83));
            }
            else
            {
                Log("Применение обновленных файлов к установке...", UpdateStep.ApplyFiles, 85);
            }
            CopyDirectoryContent(stagingFolder, installation.FolderPath, msg => Log(msg, UpdateStep.ApplyFiles, 87));

            // 8. Verify Installation
            if (!forceFullReplacement)
            {
                Log("Проверка целостности обновленной установки...", UpdateStep.VerifyInstallation, 92);
                var verifiedMeta = _detector.InspectInstallation(installation.FolderPath);
                if (!verifiedMeta.IsValidStructure)
                {
                    throw new InvalidOperationException("Целостность обновлённой структуры нарушена: отсутствуют ключевые файлы.");
                }
            }
            else
            {
                Log("Файлы новой версии скопированы (режим полной замены).", UpdateStep.VerifyInstallation, 92);
                result.WasFullReplacement = true;
            }

            // 9. Restore Runtime State
            Log("Восстановление состояния запуска...", UpdateStep.RestoreRuntimeState, 96);
            if (forceFullReplacement && !_detector.InspectInstallation(installation.FolderPath).IsValidStructure)
            {
                Log("ПРЕДУПРЕЖДЕНИЕ: Новая версия имеет нестандартную структуру; служба и автозапуск не переносились.", UpdateStep.RestoreRuntimeState, 99);
            }
            else if (serviceInfo.WasInstalled)
            {
                var strat = !string.IsNullOrEmpty(serviceInfo.StrategyName) ? serviceInfo.StrategyName : "general.bat";
                var startType = !string.IsNullOrEmpty(serviceInfo.StartType) ? serviceInfo.StartType : "auto";
                bool shouldRun = serviceInfo.State == ServiceState.Running;

                Log($"Проверка и восстановление службы zapret ({strat}, start={startType})...", UpdateStep.RestoreRuntimeState, 97);
                _runtimeController.ReinstallService(installation.FolderPath, strat, shouldRun, startType);

                if (shouldRun)
                {
                    Log("Служба zapret успешно восстановлена и запущена.", UpdateStep.RestoreRuntimeState, 99);
                }
                else
                {
                    Log("Служба zapret сохранена и оставлена остановленной (согласно состоянию до обновления).", UpdateStep.RestoreRuntimeState, 99);
                }
            }
            else if (runtimeSnapshot.WasBatRunning && !string.IsNullOrEmpty(runtimeSnapshot.ActiveBatStrategy))
            {
                var targetBat = Path.Combine(installation.FolderPath, runtimeSnapshot.ActiveBatStrategy);
                if (File.Exists(targetBat))
                {
                    Log($"Перезапуск прежней BAT-стратегии: {runtimeSnapshot.ActiveBatStrategy}...", UpdateStep.RestoreRuntimeState, 98);
                    _runtimeController.StartBat(installation.FolderPath, runtimeSnapshot.ActiveBatStrategy);
                }
                else
                {
                    Log($"ПРЕДУПРЕЖДЕНИЕ: Исходный файл стратегии '{runtimeSnapshot.ActiveBatStrategy}' не найден после обновления. Согласно политике безопасности Zapret оставлен остановленным.", UpdateStep.RestoreRuntimeState, 98);
                }
            }
            else
            {
                Log("Zapret не был запущен до обновления. Оставляем остановленным.", UpdateStep.RestoreRuntimeState, 98);
            }

            // 10. Completed
            result.Success = true;
            Log($"Обновление успешно завершено! Установлена версия: {result.NewVersion}", UpdateStep.Completed, 100);
        }
        catch (Exception ex)
        {
            Log($"ОШИБКА ОБНОВЛЕНИЯ: {ex.Message}. Запуск автоматического отката...", UpdateStep.RolledBack, 90);
            result.Success = false;
            result.ErrorMessage = ex.Message;

            // Rollback
            try
            {
                if (backupFolder != null && Directory.Exists(backupFolder))
                {
                    Log("Откат: восстановление файлов из резервного снимка...", UpdateStep.RolledBack, 95);
                    _backupService.RestoreSnapshot(backupFolder, installation.FolderPath);

                    if (serviceInfo.WasInstalled)
                    {
                        var strat = !string.IsNullOrEmpty(serviceInfo.StrategyName) ? serviceInfo.StrategyName : "general.bat";
                        var startType = !string.IsNullOrEmpty(serviceInfo.StartType) ? serviceInfo.StartType : "auto";
                        bool shouldRun = serviceInfo.State == ServiceState.Running;

                        Log("Откат: восстановление исходной службы Windows...", UpdateStep.RolledBack, 98);
                        _runtimeController.ReinstallService(installation.FolderPath, strat, shouldRun, startType);
                    }
                    else if (runtimeSnapshot.WasBatRunning && !string.IsNullOrEmpty(runtimeSnapshot.ActiveBatStrategy))
                    {
                        var targetBat = Path.Combine(installation.FolderPath, runtimeSnapshot.ActiveBatStrategy);
                        if (File.Exists(targetBat))
                        {
                            Log($"Откат: перезапуск исходной BAT-стратегии: {runtimeSnapshot.ActiveBatStrategy}...", UpdateStep.RolledBack, 98);
                            _runtimeController.StartBat(installation.FolderPath, runtimeSnapshot.ActiveBatStrategy);
                        }
                    }

                    result.WasRolledBack = true;
                    Log("Откат успешно выполнен. Исходная конфигурация восстановлена без потерь.", UpdateStep.RolledBack, 100);
                }
            }
            catch (Exception rollbackEx)
            {
                Log($"КРИТИЧЕСКАЯ ОШИБКА ОТКАТА: {rollbackEx.Message}", UpdateStep.Failed, 100);
            }
        }
        finally
        {
            // Cleanup staging
            if (stagingFolder != null && Directory.Exists(stagingFolder))
            {
                try { Directory.Delete(stagingFolder, recursive: true); } catch { }
            }
        }

        return result;
    }

    private static void ExtractZipWithPrefixStripping(string zipPath, string destinationDirectory, string rootPrefix)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var normPrefix = rootPrefix.Replace('\\', '/');

        foreach (var entry in archive.Entries)
        {
            var normName = entry.FullName.Replace('\\', '/');
            if (normName.EndsWith("/")) continue; // directory marker

            string relativePath = normName;
            if (!string.IsNullOrEmpty(normPrefix) && normName.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
            {
                relativePath = normName.Substring(normPrefix.Length);
            }

            if (string.IsNullOrWhiteSpace(relativePath)) continue;

            // Zip Slip protection
            if (relativePath.Contains("../") || relativePath.Contains("..\\") || relativePath.StartsWith("/") || relativePath.StartsWith("\\"))
            {
                throw new InvalidOperationException($"Небезопасный путь в архиве: {entry.FullName}");
            }

            var targetFilePath = Path.Combine(destinationDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var targetDir = Path.GetDirectoryName(targetFilePath);
            if (targetDir != null) Directory.CreateDirectory(targetDir);

            entry.ExtractToFile(targetFilePath, overwrite: true);
        }
    }

    private static void PreserveUserDataInStaging(string sourceInstallationPath, string stagingPath)
    {
        var filesToPreserve = BackupService.CollectFilesForBackup(sourceInstallationPath);
        foreach (var (relPath, _, _) in filesToPreserve)
        {
            // Skip ipset-all.txt and ipset-all.txt.backup because they are merged by PrepareIpSetInStaging
            if (string.Equals(relPath, Path.Combine("lists", "ipset-all.txt"), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(relPath, Path.Combine("lists", "ipset-all.txt.backup"), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyIfExists(sourceInstallationPath, stagingPath, relPath);
        }
    }

    private void PrepareIpSetInStaging(string sourceInstallationPath, string stagingPath)
    {
        var sourceLists = Path.Combine(sourceInstallationPath, "lists");
        var stagingLists = Path.Combine(stagingPath, "lists");
        Directory.CreateDirectory(stagingLists);

        var (mode, _, _) = IpSetStorageService.DetectActiveMode(sourceLists);

        // Get new official base from staging (either from backup or active)
        var stagingBackup = Path.Combine(stagingLists, "ipset-all.txt.backup");
        var stagingActive = Path.Combine(stagingLists, "ipset-all.txt");

        var newUpstreamFile = File.Exists(stagingBackup) ? stagingBackup : stagingActive;
        var newUpstreamRecords = IpSetStorageService.ParseIpList(newUpstreamFile);

        // Read user additions, removals, and unknown origin from storage
        var storageDir = _ipSetStorageService.GetInstanceStorageDirectory(sourceInstallationPath);
        var additionsFile = Path.Combine(storageDir, "user-additions.txt");
        var removalsFile = Path.Combine(storageDir, "user-removals.txt");
        var unknownOriginFile = Path.Combine(storageDir, "unknown-origin.txt");

        var userAdditions = File.Exists(additionsFile) ? IpSetStorageService.ParseIpList(additionsFile) : new List<string>();
        var userRemovals = File.Exists(removalsFile) ? new HashSet<string>(IpSetStorageService.ParseIpList(removalsFile), StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unknownOrigin = File.Exists(unknownOriginFile) ? IpSetStorageService.ParseIpList(unknownOriginFile) : new List<string>();

        // Merged list = (new_upstream ∪ user_additions ∪ unknown_origin) - user_removals
        var mergedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in newUpstreamRecords)
        {
            if (!userRemovals.Contains(r)) mergedSet.Add(r);
        }
        foreach (var r in userAdditions)
        {
            if (!userRemovals.Contains(r)) mergedSet.Add(r);
        }
        foreach (var r in unknownOrigin)
        {
            if (!userRemovals.Contains(r)) mergedSet.Add(r);
        }

        var mergedList = mergedSet.ToList();

        // Write according to active mode
        switch (mode)
        {
            case IpSetMode.Loaded:
                File.WriteAllLines(stagingActive, mergedList);
                if (File.Exists(stagingBackup))
                {
                    File.WriteAllLines(stagingBackup, mergedList);
                }
                break;

            case IpSetMode.None:
                File.WriteAllText(stagingActive, MarkerNone);
                File.WriteAllLines(stagingBackup, mergedList);
                break;

            case IpSetMode.Any:
                File.WriteAllText(stagingActive, string.Empty);
                File.WriteAllLines(stagingBackup, mergedList);
                break;

            default:
                File.WriteAllLines(stagingActive, mergedList);
                break;
        }
    }

    private static void CopyIfExists(string sourceBase, string destBase, string relativePath)
    {
        var src = Path.Combine(sourceBase, relativePath);
        if (File.Exists(src))
        {
            var dst = Path.Combine(destBase, relativePath);
            var dir = Path.GetDirectoryName(dst);
            if (dir != null) Directory.CreateDirectory(dir);
            File.Copy(src, dst, overwrite: true);
        }
    }

    private static void ClearDirectoryContent(string directoryPath, Action<string>? logWarning = null)
    {
        var dir = new DirectoryInfo(directoryPath);
        if (!dir.Exists) return;

        foreach (var file in dir.GetFiles())
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (file.Extension.Equals(".sys", StringComparison.OrdinalIgnoreCase))
                {
                    logWarning?.Invoke($"ПРЕДУПРЕЖДЕНИЕ: Драйвер {file.Name} занят системой и оставлен без удаления.");
                }
                else
                {
                    throw;
                }
            }
        }

        foreach (var subDir in dir.GetDirectories())
        {
            ClearDirectoryContent(subDir.FullName, logWarning);
            try
            {
                if (subDir.GetFiles().Length == 0 && subDir.GetDirectories().Length == 0)
                {
                    subDir.Delete();
                }
            }
            catch { }
        }
    }

    private static void CopyDirectoryContent(string sourceDir, string destinationDir, Action<string>? logWarning = null)
    {
        var dir = new DirectoryInfo(sourceDir);
        Directory.CreateDirectory(destinationDir);

        foreach (var file in dir.GetFiles())
        {
            var targetPath = Path.Combine(destinationDir, file.Name);

            if (File.Exists(targetPath))
            {
                try
                {
                    var existingFi = new FileInfo(targetPath);
                    if (existingFi.Length == file.Length &&
                        string.Equals(HashHelper.ComputeFileSha256(targetPath), HashHelper.ComputeFileSha256(file.FullName), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                catch
                {
                    // Proceed to copy if hash comparison fails
                }
            }

            try
            {
                file.CopyTo(targetPath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (file.Extension.Equals(".sys", StringComparison.OrdinalIgnoreCase) && File.Exists(targetPath))
                {
                    logWarning?.Invoke($"ПРЕДУПРЕЖДЕНИЕ: Файл драйвера {file.Name} занят ядром Windows и не был перезаписан.");
                }
                else
                {
                    throw;
                }
            }
        }

        foreach (var subDir in dir.GetDirectories())
        {
            CopyDirectoryContent(subDir.FullName, Path.Combine(destinationDir, subDir.Name), logWarning);
        }
    }
}
