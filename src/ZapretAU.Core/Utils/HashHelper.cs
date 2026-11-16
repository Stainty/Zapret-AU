using System.Security.Cryptography;

namespace ZapretAU.Core.Utils;

public static class HashHelper
{
    public static string ComputeFileSha256(string filePath)
    {
        if (!File.Exists(filePath)) return string.Empty;

        using var sha256 = SHA256.Create();
        using var stream = File.OpenRead(filePath);
        var hashBytes = sha256.ComputeHash(stream);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    public static string ComputeStringSha256(string text)
    {
        using var sha256 = SHA256.Create();
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        var hashBytes = sha256.ComputeHash(bytes);
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    public static string GenerateInstanceId(string folderPath)
    {
        var normalized = Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = ComputeStringSha256(normalized);
        var folderName = Path.GetFileName(normalized);
        // Clean folderName for path use
        var safeName = string.Join("_", folderName.Split(Path.GetInvalidFileNameChars()));
        return $"{safeName}_{hash.Substring(0, 8)}";
    }
}
