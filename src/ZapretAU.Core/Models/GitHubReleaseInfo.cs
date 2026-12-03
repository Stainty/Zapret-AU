namespace ZapretAU.Core.Models;

public class GitHubReleaseInfo
{
    public string TagName { get; set; } = string.Empty;
    public string NormalizedVersion { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
    public bool IsPrerelease { get; set; }
    public bool IsDraft { get; set; }
    public string? HtmlUrl { get; set; }

    public string? ZipAssetUrl { get; set; }
    public string? ZipAssetName { get; set; }
    public long ZipAssetSize { get; set; }

    public string? ExpectedSha256 { get; set; }
    public bool IsUpdateAvailable { get; set; }
}

public class ArchiveVerificationResult
{
    public bool IsValid { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public bool HasExpectedChecksum { get; set; }
    public bool ChecksumMatches { get; set; }
    public int EntryCount { get; set; }
    public string RootPrefix { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public bool HasWinws { get; set; }
    public bool HasServiceBat { get; set; }
    public bool HasLists { get; set; }
    public bool IsStructureMismatch { get; set; }
}
