using System.Net.Http.Headers;
using System.Text.Json;
using ZapretAU.Core.Interfaces;
using ZapretAU.Core.Models;
using ZapretAU.Core.Utils;

namespace ZapretAU.Core.Services;

public class IpSetSyncService
{
    private static readonly HttpClient HttpClient = CreateClient();
    private readonly IpSetStorageService _storageService;
    private readonly IRuntimeStateController _runtimeController;
    private const string MarkerNone = "203.0.113.113/32";

    public IpSetSyncService(IpSetStorageService storageService, IRuntimeStateController runtimeController)
    {
        _storageService = storageService;
        _runtimeController = runtimeController;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ZapretAU-Sync", "1.0"));
        return client;
    }

    public async Task<IpSetSyncResult> SynchronizeAsync(
        string installationPath,
        string? customUpstreamUrl = null,
        bool restartRuntimeIfActive = true,
        CancellationToken cancellationToken = default)
    {
        var result = new IpSetSyncResult();
        var storageDir = _storageService.GetInstanceStorageDirectory(installationPath);
        var metaFile = Path.Combine(storageDir, "metadata.json");

        var defaultUrl = "https://raw.githubusercontent.com/Flowseal/zapret-discord-youtube/refs/heads/main/.service/ipset-service.txt";
        var url = customUpstreamUrl;
        if (url == null)
        {
            if (File.Exists(metaFile))
            {
                var existingMeta = LoadMetadata(metaFile, installationPath);
                url = existingMeta.UpstreamUrl;
            }
            else
            {
                url = defaultUrl;
            }
        }

        // 1. Download latest upstream database from Flowseal repository
        string newUpstreamContent;
        try
        {
            using var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                result.Success = false;
                result.Message = $"Ошибка загрузки официальной базы IPSet: HTTP {(int)response.StatusCode}";
                return result;
            }

            newUpstreamContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = $"Ошибка сетевого подключения при загрузке IPSet: {ex.Message}";
            return result;
        }

        var newUpstreamRecords = IpSetStorageService.ParseIpListFromText(newUpstreamContent);
        if (newUpstreamRecords.Count == 0)
        {
            result.Success = false;
            result.Message = "Загруженная официальная база IPSet пуста или имеет неверный формат.";
            return result;
        }

        result.UpstreamCount = newUpstreamRecords.Count;

        // 2. If storage not initialized, initialize it with the fresh upstream content so custom IPs are placed in unknown-origin
        if (!File.Exists(metaFile))
        {
            _storageService.InitializeOrMigrate(installationPath, newUpstreamContent);
        }

        var meta = LoadMetadata(metaFile, installationPath);

        // 3. Three-way merge algorithm
        var listsDir = Path.Combine(installationPath, "lists");
        var (mode, _, _) = IpSetStorageService.DetectActiveMode(listsDir);

        var currentFile = mode switch
        {
            IpSetMode.Loaded => Path.Combine(listsDir, "ipset-all.txt"),
            _ => Path.Combine(listsDir, "ipset-all.txt.backup")
        };

        var currentRecords = IpSetStorageService.ParseIpList(currentFile);

        var upstreamLastFile = Path.Combine(storageDir, "upstream-last-success.txt");
        var effectiveLastFile = Path.Combine(storageDir, "effective-last-written.txt");
        var additionsFile = Path.Combine(storageDir, "user-additions.txt");
        var removalsFile = Path.Combine(storageDir, "user-removals.txt");
        var unknownOriginFile = Path.Combine(storageDir, "unknown-origin.txt");

        var oldEffective = File.Exists(effectiveLastFile) ? IpSetStorageService.ParseIpList(effectiveLastFile) : currentRecords;
        var oldAdditions = File.Exists(additionsFile) ? IpSetStorageService.ParseIpList(additionsFile) : new List<string>();
        var oldRemovals = File.Exists(removalsFile) ? new HashSet<string>(IpSetStorageService.ParseIpList(removalsFile), StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unknownOrigin = File.Exists(unknownOriginFile) ? IpSetStorageService.ParseIpList(unknownOriginFile) : new List<string>();

        // Detect manual changes made to the file since last sync
        var oldEffectiveSet = new HashSet<string>(oldEffective, StringComparer.OrdinalIgnoreCase);
        var currentSet = new HashSet<string>(currentRecords, StringComparer.OrdinalIgnoreCase);

        var addedNow = currentRecords.Where(r => !oldEffectiveSet.Contains(r)).ToList();
        var removedNow = oldEffective.Where(r => !currentSet.Contains(r)).ToList();

        // Update user additions & removals
        var userAdditionsSet = new HashSet<string>(oldAdditions, StringComparer.OrdinalIgnoreCase);
        foreach (var r in addedNow)
        {
            userAdditionsSet.Add(r);
            oldRemovals.Remove(r); // Adding un-tombstones previously removed record
        }

        foreach (var r in removedNow)
        {
            userAdditionsSet.Remove(r);
            oldRemovals.Add(r); // Tombstone deliberately removed record
        }

        result.UserAdditionsCount = userAdditionsSet.Count;
        result.UserRemovalsCount = oldRemovals.Count;

        // Calculate final effective list: (new_upstream ∪ user_additions ∪ unknown_origin) - user_removals
        var finalSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in newUpstreamRecords)
        {
            if (!oldRemovals.Contains(r)) finalSet.Add(r);
        }
        foreach (var r in userAdditionsSet)
        {
            if (!oldRemovals.Contains(r)) finalSet.Add(r);
        }
        foreach (var r in unknownOrigin)
        {
            if (!oldRemovals.Contains(r)) finalSet.Add(r);
        }

        var finalRecords = finalSet.ToList();
        result.TotalEffectiveCount = finalRecords.Count;

        // Count upstream changes
        var oldUpstreamRecords = File.Exists(upstreamLastFile) ? IpSetStorageService.ParseIpList(upstreamLastFile) : new List<string>();
        var oldUpstreamSet = new HashSet<string>(oldUpstreamRecords, StringComparer.OrdinalIgnoreCase);
        var newUpstreamSet = new HashSet<string>(newUpstreamRecords, StringComparer.OrdinalIgnoreCase);

        result.AddedFromUpstream = newUpstreamRecords.Count(r => !oldUpstreamSet.Contains(r));
        result.RemovedFromUpstream = oldUpstreamRecords.Count(r => !newUpstreamSet.Contains(r));

        // 4. Atomic write according to active mode
        var activePath = Path.Combine(listsDir, "ipset-all.txt");
        var backupPath = Path.Combine(listsDir, "ipset-all.txt.backup");

        switch (mode)
        {
            case IpSetMode.Loaded:
                File.WriteAllLines(activePath, finalRecords);
                if (File.Exists(backupPath)) File.WriteAllLines(backupPath, finalRecords);
                break;

            case IpSetMode.None:
                File.WriteAllText(activePath, MarkerNone);
                File.WriteAllLines(backupPath, finalRecords);
                break;

            case IpSetMode.Any:
                File.WriteAllText(activePath, string.Empty);
                File.WriteAllLines(backupPath, finalRecords);
                break;

            default:
                File.WriteAllLines(activePath, finalRecords);
                break;
        }

        // 5. Update state storage
        File.WriteAllLines(upstreamLastFile, newUpstreamRecords);
        File.WriteAllLines(effectiveLastFile, finalRecords);
        File.WriteAllLines(additionsFile, userAdditionsSet);
        File.WriteAllLines(removalsFile, oldRemovals);

        meta.LastSyncDate = DateTime.UtcNow;
        meta.UpstreamRecordsCount = newUpstreamRecords.Count;
        meta.UserAdditionsCount = userAdditionsSet.Count;
        meta.UserRemovalsCount = oldRemovals.Count;
        meta.EffectiveRecordsCount = finalRecords.Count;
        meta.UpstreamSha256 = HashHelper.ComputeStringSha256(newUpstreamContent);

        File.WriteAllText(metaFile, JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));

        // 6. Controlled restart if requested and active
        if (restartRuntimeIfActive)
        {
            // If service is running, restart service
            var winwsProcesses = _runtimeController.StopProcesses(installationPath, 3);
            result.RestartedRuntime = true;
        }

        result.Success = true;
        result.Message = $"IPSet успешно синхронизирован! Upstream: {newUpstreamRecords.Count} (+{result.AddedFromUpstream}, -{result.RemovedFromUpstream}), всего в списке: {finalRecords.Count}.";
        return result;
    }

    private static IpSetMetadata LoadMetadata(string metaFile, string installationPath)
    {
        try
        {
            if (File.Exists(metaFile))
            {
                var json = File.ReadAllText(metaFile);
                var meta = JsonSerializer.Deserialize<IpSetMetadata>(json);
                if (meta != null) return meta;
            }
        }
        catch { }

        return new IpSetMetadata
        {
            InstanceId = HashHelper.GenerateInstanceId(installationPath),
            InstallationPath = installationPath
        };
    }
}
