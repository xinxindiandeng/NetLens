namespace NetLens.Modules.Rules;

/// <summary>回抓匹配器选项（权重与阈值）。</summary>
/// <param name="MinConfidence">最低置信度（默认 0.62）。</param>
/// <param name="AmbiguityDelta">歧义判定差值（默认 0.08）。</param>
/// <param name="MaxLatency">最大时间延迟（默认 30 秒）。</param>
/// <param name="MaxCandidatesPerExpectation">单个期望最多参与排序的候选数（默认 8）。</param>
/// <param name="TokenWeight">令牌信号权重。</param>
/// <param name="FingerprintWeight">指纹信号权重。</param>
/// <param name="FlowWeight">流匹配信号权重。</param>
/// <param name="DirectionWeight">方向信号权重。</param>
/// <param name="LengthWeight">长度信号权重。</param>
/// <param name="TimeWeight">时间接近度权重。</param>
/// <param name="ExchangeWeight">会话连续性权重。</param>
public sealed record RecaptureMatchOptions(
    double MinConfidence = 0.62,
    double AmbiguityDelta = 0.08,
    TimeSpan? MaxLatency = null,
    int MaxCandidatesPerExpectation = 8,
    double TokenWeight = 0.30,
    double FingerprintWeight = 0.45,
    double FlowWeight = 0.25,
    double DirectionWeight = 0.10,
    double LengthWeight = 0.15,
    double TimeWeight = 0.15,
    double ExchangeWeight = 0.25)
{
    /// <summary>生效的最大延迟。</summary>
    public TimeSpan EffectiveMaxLatency => MaxLatency ?? TimeSpan.FromSeconds(30);
}
