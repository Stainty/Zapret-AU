namespace ZapretAU.Core.Utils;

public sealed class InstallationLock : IDisposable
{
    private readonly Mutex? _mutex;
    private readonly FileStream? _lockStream;
    private readonly string _lockFilePath;
    private bool _disposed;

    private InstallationLock(Mutex? mutex, FileStream? lockStream, string lockFilePath)
    {
        _mutex = mutex;
        _lockStream = lockStream;
        _lockFilePath = lockFilePath;
    }

    public static InstallationLock? TryAcquire(string installationPath)
    {
        var instanceId = HashHelper.GenerateInstanceId(installationPath);
        var mutexName = $"Local\\ZapretAU_Lock_{instanceId}";

        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, mutexName);
            if (!mutex.WaitOne(TimeSpan.FromMilliseconds(500), false))
            {
                mutex.Dispose();
                return null;
            }
        }
        catch (AbandonedMutexException)
        {
            // Abandoned mutex by previously crashed process is safely acquired
        }
        catch
        {
            mutex = null;
        }

        // Also acquire cross-process file lock
        var lockDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Locks");
        try
        {
            Directory.CreateDirectory(lockDir);
        }
        catch { }

        var lockFile = Path.Combine(lockDir, $"{instanceId}.lock");
        FileStream? stream = null;
        try
        {
            stream = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var content = System.Text.Encoding.UTF8.GetBytes($"{Environment.ProcessId}\n{DateTime.UtcNow:O}");
            stream.SetLength(0);
            stream.Write(content, 0, content.Length);
            stream.Flush();
        }
        catch
        {
            if (mutex != null)
            {
                try { mutex.ReleaseMutex(); } catch { }
                mutex.Dispose();
            }
            return null;
        }

        return new InstallationLock(mutex, stream, lockFile);
    }

    public static bool IsLocked(string installationPath)
    {
        var instanceId = HashHelper.GenerateInstanceId(installationPath);
        var lockDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZapretAU", "Locks");
        var lockFile = Path.Combine(lockDir, $"{instanceId}.lock");

        if (!File.Exists(lockFile)) return false;

        try
        {
            using var stream = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_lockStream != null)
        {
            try
            {
                _lockStream.Dispose();
                if (File.Exists(_lockFilePath))
                {
                    File.Delete(_lockFilePath);
                }
            }
            catch { }
        }

        if (_mutex != null)
        {
            try
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
            }
            catch { }
        }
    }
}
