namespace NetLens.Modules.Classification;

/// <summary>安全风险识别选项。</summary>
public sealed record SecurityRuleOptions(
    bool DetectPii = true,
    bool DetectCredentials = true,
    int MaxScanBytes = 16 * 1024);
