namespace NetLens.Modules.Flows;

using System.Text;

/// <summary>一条完整的 Server-Sent Events 事件（空行分隔、多行 <c>data</c> 已合并）。</summary>
/// <param name="EventName"><c>event:</c> 字段（未给出为 <c>null</c>，按规范等同 <c>message</c>）。</param>
/// <param name="Data">合并后的数据（多行以 <c>\n</c> 连接）。</param>
/// <param name="Id">最近一次 <c>id:</c> 字段（未给出为 <c>null</c>）。</param>
/// <param name="RetryMilliseconds">最近一次 <c>retry:</c> 字段（未给出为 <c>null</c>）。</param>
/// <param name="Timestamp">事件结束（空行到达）时间。</param>
public sealed record SseEvent(string? EventName, string Data, string? Id, int? RetryMilliseconds, DateTimeOffset Timestamp);

/// <summary>
/// Server-Sent Events 事件聚合：按响应方向喂入字节，按行解析 <c>data/event/id/retry</c> 字段，
/// 空行到达即输出一条完整事件（多行 <c>data</c> 以换行合并）；注释行（<c>:</c> 开头）与未知字段忽略。
/// </summary>
/// <remarks>
/// 遵循 WHATWG 规范：行结束符支持 <c>\r</c>、<c>\n</c>、<c>\r\n</c>；流开头 UTF-8 BOM 跳过；
/// <c>id</c>/<c>retry</c> 为连接级状态（跨事件保持），<c>event</c> 每事件重置；无 <c>data</c> 字段的块不派发事件。
/// ponytail: 只做事件切分，不做重连（<c>retry</c>/<c>Last-Event-ID</c>）语义；
/// 单事件超过 <see cref="MaxEventBytes"/> 时丢弃并置 <see cref="Error"/>。
/// </remarks>
public sealed class SseEventAssembler
{
    /// <summary>单条事件的数据上限（超出即丢弃）。</summary>
    public const int MaxEventBytes = 1024 * 1024;

    private byte[] _buffer = [];
    private int _start;
    private int _count;
    private readonly StringBuilder _data = new();
    private string? _eventName;
    private string? _id;
    private int? _retry;
    private bool _hasData;
    private bool _bomChecked;

    /// <summary>最近一次错误（事件超限）；置位后该方向不再输出事件。</summary>
    public string? Error { get; private set; }

    /// <summary>喂入响应方向的连续字节，返回本次新完成的事件。</summary>
    /// <param name="data">连续字节块。</param>
    /// <param name="timestamp">该块到达时间。</param>
    public IReadOnlyList<SseEvent> Append(ReadOnlyMemory<byte> data, DateTimeOffset timestamp)
    {
        if (Error is not null || data.IsEmpty)
        {
            return Array.Empty<SseEvent>();
        }

        AppendToBuffer(data);
        StripBom();
        List<SseEvent>? events = null;
        while (TryReadLine(out var line))
        {
            HandleLine(line, timestamp, ref events);
            if (Error is not null)
            {
                return events ?? [];
            }
        }

        return events ?? [];
    }

    /// <summary>流结束收尾：把尚未以空行结束的字段按一条事件输出（不完整事件也保留可见）。</summary>
    /// <param name="timestamp">结束时间。</param>
    public IReadOnlyList<SseEvent> Flush(DateTimeOffset timestamp)
    {
        if (Error is not null)
        {
            return Array.Empty<SseEvent>();
        }

        // 末尾无换行的残留行按一行处理。
        if (_count > 0)
        {
            var line = Encoding.UTF8.GetString(_buffer, _start, _count).TrimEnd('\r');
            _start = 0;
            _count = 0;
            List<SseEvent>? pending = null;
            HandleLine(line, timestamp, ref pending);
            if (pending is { Count: > 0 })
            {
                var tail = Complete(timestamp);
                if (tail is not null)
                {
                    pending.Add(tail);
                }

                return pending;
            }
        }

        var last = Complete(timestamp);
        return last is null ? Array.Empty<SseEvent>() : [last];
    }

    private void HandleLine(string line, DateTimeOffset timestamp, ref List<SseEvent>? events)
    {
        if (line.Length == 0)
        {
            var completed = Complete(timestamp);
            if (completed is not null)
            {
                (events ??= []).Add(completed);
            }

            return;
        }

        if (line[0] == ':')
        {
            // 注释/心跳行（如 ": keep-alive"）不产生事件。
            return;
        }

        var colon = line.IndexOf(':');
        var name = colon < 0 ? line : line[..colon];
        var value = colon < 0 ? string.Empty : line[(colon + 1)..];
        if (value.Length > 0 && value[0] == ' ')
        {
            value = value[1..];
        }

        switch (name)
        {
            case "data":
                _data.Append(value).Append('\n');
                _hasData = true;
                if (_data.Length > MaxEventBytes)
                {
                    Error ??= "SSE 事件数据超过上限。";
                    _data.Clear();
                    _hasData = false;
                }

                break;
            case "event":
                // 同一次事件内多次出现时以最后一次为准，空行后重置。
                _eventName = value;
                break;
            case "id":
                // 规范：含 NUL 的 id 字段整体忽略。
                if (!value.Contains('\0'))
                {
                    _id = value;
                }

                break;
            case "retry":
                // 规范：retry 只接受纯数字。
                if (value.Length > 0 && int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var retry))
                {
                    _retry = retry;
                }

                break;
            default:
                break;
        }
    }

    private SseEvent? Complete(DateTimeOffset timestamp)
    {
        // 规范：无 data 字段的块不派发事件（event/id 仍保留其连接级语义）。
        if (!_hasData)
        {
            _data.Clear();
            _eventName = null;
            return null;
        }

        var text = _data.ToString();
        if (text.EndsWith('\n'))
        {
            text = text[..^1];
        }

        var result = new SseEvent(_eventName, text, _id, _retry, timestamp);
        _data.Clear();
        _eventName = null;
        _hasData = false;
        return result;
    }

    private bool TryReadLine(out string line)
    {
        line = string.Empty;
        var span = _buffer.AsSpan(_start, _count);
        for (var i = 0; i < span.Length; i++)
        {
            var current = span[i];
            if (current == (byte)'\n')
            {
                line = Encoding.UTF8.GetString(span[..i]);
                Consume(i + 1);
                return true;
            }

            if (current != (byte)'\r')
            {
                continue;
            }

            if (i + 1 == span.Length)
            {
                // 末尾的 \r 需等下一块判断是否与 \n 组成一行结束符。
                return false;
            }

            line = Encoding.UTF8.GetString(span[..i]);
            Consume(i + (span[i + 1] == (byte)'\n' ? 2 : 1));
            return true;
        }

        return false;
    }

    /// <summary>跳过流开头的 UTF-8 BOM（仅检查一次）。</summary>
    private void StripBom()
    {
        if (_bomChecked || _count == 0)
        {
            return;
        }

        if (_buffer[_start] != 0xEF)
        {
            _bomChecked = true;
            return;
        }

        if (_count < 3)
        {
            return;
        }

        _bomChecked = true;
        if (_buffer[_start + 1] == 0xBB && _buffer[_start + 2] == 0xBF)
        {
            Consume(3);
        }
    }

    private void Consume(int bytes)
    {
        _start += bytes;
        _count -= bytes;
        if (_count == 0)
        {
            _start = 0;
        }
    }

    private void AppendToBuffer(ReadOnlyMemory<byte> data)
    {
        var needed = _count + data.Length;
        if (_start + needed > _buffer.Length)
        {
            if (_start > 0)
            {
                Buffer.BlockCopy(_buffer, _start, _buffer, 0, _count);
                _start = 0;
            }

            if (needed > _buffer.Length)
            {
                Array.Resize(ref _buffer, Math.Max(needed, Math.Max(256, _buffer.Length * 2)));
            }
        }

        data.Span.CopyTo(_buffer.AsSpan(_start + _count));
        _count = needed;
    }
}
