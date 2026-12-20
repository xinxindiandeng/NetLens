namespace NetLens.Modules.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 分类管线：按 <see cref="IClassifier.Order"/> 升序执行分类器、隔离单个分类器异常（CLS-2001）、聚合贡献并缓存结果。
/// </summary>
public sealed class ClassificationPipeline
{
    private const string Category = "NetLens.Modules.Classification.ClassificationPipeline";

    private readonly IClassifier[] _classifiers;
    private readonly ClassificationCache? _cache;
    private readonly ILogSink _log;

    /// <summary>构造分类管线。</summary>
    public ClassificationPipeline(IReadOnlyList<IClassifier> classifiers, ILogSink? log = null, ClassificationCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(classifiers);
        _classifiers = [.. classifiers.OrderBy(static item => item.Order)];
        _log = log ?? NullLogSink.Instance;
        _cache = cache;
    }

    /// <summary>参与管线的分类器数量。</summary>
    public int ClassifierCount => _classifiers.Length;

    /// <summary>对输入执行分类；单个分类器异常只记录并跳过，不影响其余分类器。</summary>
    public async ValueTask<ClassificationResult> ClassifyAsync(ClassificationInput input, CancellationToken ct)
    {
        var key = _cache is null ? 0UL : FeatureHasher.Hash(input);
        if (_cache is not null && _cache.TryGet(key, out var cached))
        {
            return cached;
        }

        var aggregator = new Aggregator(input);
        foreach (var classifier in _classifiers)
        {
            ct.ThrowIfCancellationRequested();
            ClassificationContribution contribution;
            try
            {
                contribution = await classifier.ClassifyAsync(input, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Write(new LogEntry(
                    DateTimeOffset.UtcNow,
                    LogLevel.Warn,
                    Category,
                    LogEvents.ClassifierException,
                    $"分类器 {classifier.Id} 异常：{ex.Message}",
                    ex,
                    PacketId: input.Packet.Id));
                continue;
            }

            aggregator.Add(classifier.Id, contribution);
        }

        var result = aggregator.Build();
        _cache?.Set(key, result);
        return result;
    }

    private sealed class Aggregator
    {
        private readonly ClassificationInput _input;
        private readonly List<string> _categories = [];
        private readonly List<string> _riskTags = [];
        private readonly List<ClassificationEvidence> _evidence = [];
        private string? _primary;
        private string? _contentType;
        private RiskLevel _risk = RiskLevel.None;
        private double _confidence;

        public Aggregator(ClassificationInput input)
        {
            _input = input;
        }

        public void Add(string classifierId, ClassificationContribution? contribution)
        {
            if (contribution is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(contribution.Category))
            {
                var category = contribution.Category!;
                _primary ??= category;
                if (!_categories.Contains(category))
                {
                    _categories.Add(category);
                }
            }

            if (_contentType is null && !string.IsNullOrWhiteSpace(contribution.ContentType))
            {
                _contentType = contribution.ContentType;
            }

            if (contribution.Risk is { } risk && risk > _risk)
            {
                _risk = risk;
            }

            if (contribution.RiskTags is { Count: > 0 } tags)
            {
                foreach (var tag in tags)
                {
                    if (!_riskTags.Contains(tag))
                    {
                        _riskTags.Add(tag);
                    }
                }
            }

            if (contribution.Confidence > _confidence)
            {
                _confidence = contribution.Confidence;
            }

            if (!string.IsNullOrWhiteSpace(contribution.Evidence))
            {
                _evidence.Add(new ClassificationEvidence(classifierId, contribution.Evidence!, contribution.Confidence));
            }
        }

        public ClassificationResult Build()
        {
            if (_categories.Count == 0)
            {
                _categories.Add(ClassificationCategories.Unknown);
            }

            var protocol = _input.Packet.AppProtocol != ProtocolId.Unknown ? _input.Packet.AppProtocol : _input.Packet.TopProtocol;
            return new ClassificationResult(
                _primary ?? ClassificationCategories.Unknown,
                [.. _categories],
                _contentType,
                protocol,
                _risk,
                [.. _riskTags],
                Math.Clamp(_confidence, 0, 1),
                [.. _evidence],
                Array.Empty<string>(),
                ClassificationSource.Heuristic);
        }
    }
}
