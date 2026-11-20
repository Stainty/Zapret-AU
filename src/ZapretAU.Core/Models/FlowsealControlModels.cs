namespace ZapretAU.Core.Models;

public class GameFilterSettings
{
    public string Mode { get; set; } = "disabled"; // disabled, all, tcp, udp
    public string TcpRange { get; set; } = "1024-65535";
    public string UdpRange { get; set; } = "1024-65535";

    public bool IsEnabled => !string.Equals(Mode, "disabled", StringComparison.OrdinalIgnoreCase);

    public string DisplayStatus => Mode.ToLowerInvariant() switch
    {
        "all" => "Включен (TCP и UDP)",
        "tcp" => "Включен (Только TCP)",
        "udp" => "Включен (Только UDP)",
        _ => "Отключен"
    };
}

public class FakeFileInfo
{
    public string FileName { get; set; } = string.Empty;
    public string BaseName { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
    public string DisplayName => string.IsNullOrWhiteSpace(BaseName) ? FileName : BaseName;

    public override string ToString() => BaseName;
}

public enum DiagnosticSeverity
{
    Success,
    Warning,
    Error
}

public class DiagnosticItem
{
    public string Title { get; set; } = string.Empty;
    public DiagnosticSeverity Severity { get; set; } = DiagnosticSeverity.Success;
    public string Message { get; set; } = string.Empty;
    public string? Recommendation { get; set; }
    public bool HasRecommendation => !string.IsNullOrWhiteSpace(Recommendation);

    public string SeverityColor => Severity switch
    {
        DiagnosticSeverity.Success => "#059669", // green
        DiagnosticSeverity.Warning => "#D97706", // amber
        DiagnosticSeverity.Error => "#DC2626",   // red
        _ => "#64748B"
    };

    public string SeverityBadgeBackground => Severity switch
    {
        DiagnosticSeverity.Success => "#2610B981",
        DiagnosticSeverity.Warning => "#26F59E0B",
        DiagnosticSeverity.Error => "#26EF4444",
        _ => "#266B7280"
    };

    public string SeverityIcon => Severity switch
    {
        DiagnosticSeverity.Success => "\uf3c0",
        DiagnosticSeverity.Warning => "\ufdeb",
        DiagnosticSeverity.Error => "\uf4ec",
        _ => "\uf7ff"
    };
}
