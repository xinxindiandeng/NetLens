namespace NetLens.Kernel.Events;

/// <summary>轨迹更新事件（节点/回抓边/状态变化后由服务发布，界面实时刷新时间线）。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="Update">增量内容。</param>
/// <param name="At">时间。</param>
public sealed record LineageUpdatedEvent(
    Guid LineageId,
    Models.LineageUpdate Update,
    DateTimeOffset At);

/// <summary>改包阶段变化事件。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="PlanId">计划 ID。</param>
/// <param name="Stage">阶段。</param>
/// <param name="Error">错误（成功为 <c>null</c>）。</param>
/// <param name="At">时间。</param>
public sealed record ModificationStageChangedEvent(
    Guid LineageId,
    Guid PlanId,
    Models.ModificationStage Stage,
    Primitives.ErrorInfo? Error,
    DateTimeOffset At);

/// <summary>回抓关联命中事件。</summary>
/// <param name="LineageId">轨迹 ID。</param>
/// <param name="Link">回抓边。</param>
/// <param name="At">时间。</param>
public sealed record RecaptureLinkedEvent(
    Guid LineageId,
    Models.RecaptureLink Link,
    DateTimeOffset At);
