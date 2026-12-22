namespace NetLens.Modules.Update;

using System.Collections.Concurrent;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 回滚点管理最小实现：仅登记回滚点元数据（不执行文件备份），回滚执行如实返回 <see cref="ErrorKind.Unsupported"/>；
/// 支持列出与清理回滚点。
/// </summary>
public sealed class InMemoryRollbackManager : IRollbackManager
{
    private readonly ConcurrentDictionary<Guid, UpdateRollbackPoint> _points = new();
    private readonly IClock _clock;

    /// <summary>创建回滚点管理器。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public InMemoryRollbackManager(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <inheritdoc />
    public Task<UpdateRollbackPoint> CreateAsync(UpdatePlan plan, IReadOnlyList<string> backedUpFiles, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(backedUpFiles);
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        var point = new UpdateRollbackPoint(
            id,
            plan.TargetVersion,
            plan.Mode,
            _clock.UtcNow,
            Path.Combine("updates", "rollback", id.ToString("N")),
            [.. plan.Components.Select(static component => component.ComponentId)],
            plan.Files);
        _points[id] = point;
        return Task.FromResult(point);
    }

    /// <inheritdoc />
    public Task<RollbackResult> RollbackAsync(Guid rollbackPointId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_points.ContainsKey(rollbackPointId))
        {
            return Task.FromResult(new RollbackResult(
                false,
                rollbackPointId,
                null,
                [],
                false,
                new ErrorInfo(ErrorKind.NotFound, "update.rollback_point_not_found", $"回滚点不存在：{rollbackPointId}。"),
                _clock.UtcNow));
        }

        return Task.FromResult(new RollbackResult(
            false,
            rollbackPointId,
            null,
            [],
            false,
            new ErrorInfo(ErrorKind.Unsupported, "update.rollback_unsupported", "回滚文件恢复尚未实现：当前仅登记回滚点元数据。"),
            _clock.UtcNow));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<UpdateRollbackPoint>> ListAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<UpdateRollbackPoint> result = [.. _points.Values.OrderByDescending(static point => point.CreatedAt)];
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<int> PruneAsync(int keep = 3, TimeSpan? maxAge = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (keep < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(keep), "保留条数不能为负。");
        }

        if (maxAge is { } age && age < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAge), "最大保留时长不能为负。");
        }

        var now = _clock.UtcNow;
        var ordered = _points.Values.OrderByDescending(static point => point.CreatedAt).ToArray();
        var removed = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            var point = ordered[i];
            var expired = maxAge is { } limit && now - point.CreatedAt > limit;
            if (i >= keep || expired)
            {
                if (_points.TryRemove(point.Id, out _))
                {
                    removed++;
                }
            }
        }

        return Task.FromResult(removed);
    }
}
