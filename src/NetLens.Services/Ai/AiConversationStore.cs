namespace NetLens.Services.Ai;

using NetLens.Kernel.Models;

/// <summary>
/// AI 对话历史存储（M13）：内存级保存最近若干次对话（当前按进程生命周期，重启丢失）。
/// 只保存已脱敏的消息文本；超出上限时淘汰最久未更新的对话。
/// </summary>
public sealed class AiConversationStore
{
    private readonly object _gate = new();
    private readonly List<AiConversation> _items = [];
    private readonly int _maxConversations;

    /// <summary>构造对话存储。</summary>
    /// <param name="maxConversations">最多保留的对话数（至少 1）。</param>
    public AiConversationStore(int maxConversations = 200)
    {
        _maxConversations = Math.Max(1, maxConversations);
    }

    /// <summary>最多保留的对话数。</summary>
    public int MaxConversations => _maxConversations;

    /// <summary>当前已保存的对话数。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>保存（新建或覆盖）一次对话；超出上限时淘汰最旧项。</summary>
    /// <param name="conversation">对话快照。</param>
    /// <param name="ct">取消令牌。</param>
    public Task SaveAsync(AiConversation conversation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _items.RemoveAll(item => item.Id == conversation.Id);
            _items.Add(conversation);
            _items.Sort((a, b) => a.UpdatedAt.CompareTo(b.UpdatedAt));
            while (_items.Count > _maxConversations)
            {
                _items.RemoveAt(0);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>列出对话（按更新时间升序）；指定会话 Id 时只返回该会话的对话。</summary>
    /// <param name="sessionId">抓包会话 Id（可空，不过滤）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<AiConversation>> ListAsync(long? sessionId = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<AiConversation> result = sessionId is { } sid
                ? _items.Where(item => item.SessionId == sid).ToList()
                : _items.ToList();
            return Task.FromResult(result);
        }
    }

    /// <summary>按 Id 取对话。</summary>
    /// <param name="id">对话 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiConversation?> GetAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_items.FirstOrDefault(item => item.Id == id));
        }
    }

    /// <summary>删除对话；不存在返回 <c>false</c>。</summary>
    /// <param name="id">对话 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_items.RemoveAll(item => item.Id == id) > 0);
        }
    }
}
