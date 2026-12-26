namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Values;

/// <summary>保存（新增或覆盖同名）一个值定义。</summary>
/// <param name="Item">值定义。</param>
public sealed record SaveValueItemCommand(ValueItemDto Item);

/// <summary>删除一个值定义。</summary>
/// <param name="Name">值名称。</param>
public sealed record DeleteValueItemCommand(string Name);

/// <summary>求值命令：指定 <paramref name="Name"/> 时只求该值，否则求全部值（逐行返回成功 / 失败）。</summary>
/// <param name="Name">值名称（可空）。</param>
/// <param name="PacketHex">封包 Hex（仅封包取值需要；可空）。</param>
public sealed record EvaluateValuesCommand(string? Name = null, string? PacketHex = null);

/// <summary>导入取值器方案文档（JSON）。</summary>
/// <param name="Json">方案 JSON 文本。</param>
public sealed record ImportValueSetCommand(string Json);

/// <summary>
/// 用例：取值器值库（§6.1 / UI 规范 §26.4.8）：值定义增删改查、求值（循环引用 / 步数上限由
/// <see cref="ValueSetEvaluator"/> 检测，保存表达式时即拒绝循环与非法定义）、方案导入导出。
/// 值库保存在用例实例（组合根单例）内存中；持久化与分类管理留待后续。
/// </summary>
public sealed class ManageValueLibraryUseCase
{
    private readonly object _sync = new();
    private readonly List<ValueItem> _items = [];
    private readonly List<string> _categories = [];
    private readonly Dictionary<string, string> _itemCategories = new(StringComparer.Ordinal);
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    public ManageValueLibraryUseCase(UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>列出全部值定义（按名称升序）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<ValueItemDto>>> ListAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-value-library",
            token =>
            {
                token.ThrowIfCancellationRequested();
                lock (_sync)
                {
                    IReadOnlyList<ValueItemDto> list = [.. _items.OrderBy(item => item.Name, StringComparer.Ordinal).Select(ToDto)];
                    return Task.FromResult(Result<IReadOnlyList<ValueItemDto>>.Success(list));
                }
            },
            ct);

    /// <summary>保存值定义（同名覆盖）；定义非法或表达式求值失败（含循环引用）返回校验失败。</summary>
    /// <param name="command">保存命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ValueItemDto>> SaveAsync(SaveValueItemCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "save-value-item",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var item = FromDto(command.Item ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_item", "值定义不能为空。")));
                var name = item.Name.Trim();
                ValidateDefinition(item with { Name = name }, ReplacePreview(name, item with { Name = name }));
                lock (_sync)
                {
                    var index = _items.FindIndex(existing => string.Equals(existing.Name, name, StringComparison.Ordinal));
                    if (index >= 0)
                    {
                        _items[index] = item with { Name = name };
                    }
                    else
                    {
                        _items.Add(item with { Name = name });
                    }

                    return Task.FromResult(Result<ValueItemDto>.Success(ToDto(item with { Name = name })));
                }
            },
            ct);
    }

    /// <summary>删除值定义；不存在返回成功且值为 <c>false</c>。</summary>
    /// <param name="command">删除命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> DeleteAsync(DeleteValueItemCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "delete-value-item",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var name = (command.Name ?? string.Empty).Trim();
                lock (_sync)
                {
                    var index = _items.FindIndex(item => string.Equals(item.Name, name, StringComparison.Ordinal));
                    if (index < 0)
                    {
                        return Task.FromResult(Result<bool>.Success(false));
                    }

                    _items.RemoveAt(index);
                    _itemCategories.Remove(name);
                    return Task.FromResult(Result<bool>.Success(true));
                }
            },
            ct);
    }

    /// <summary>求值：封包 Hex 非法返回校验失败；单个值失败仅在结果项中标记原因（不影响其它值）。</summary>
    /// <param name="command">求值命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<ValueEvaluationDto>>> EvaluateAsync(EvaluateValuesCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "evaluate-value-library",
            token =>
            {
                token.ThrowIfCancellationRequested();
                byte[] packet;
                try
                {
                    packet = string.IsNullOrWhiteSpace(command.PacketHex) ? [] : PacketValueReader.ParsePacket(command.PacketHex);
                }
                catch (FormatException ex)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_packet", ex.Message));
                }

                List<ValueItem> snapshot;
                lock (_sync)
                {
                    snapshot = [.. _items.OrderBy(item => item.Name, StringComparer.Ordinal)];
                }

                if (!string.IsNullOrWhiteSpace(command.Name))
                {
                    var needle = command.Name.Trim();
                    snapshot = [.. snapshot.Where(item => string.Equals(item.Name, needle, StringComparison.Ordinal))];
                    if (snapshot.Count == 0)
                    {
                        throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "app.values.not_found", $"未定义的值「{needle}」。"));
                    }
                }

                var evaluator = new ValueSetEvaluator(snapshot, packet);
                IReadOnlyList<ValueEvaluationDto> results =
                [
                    .. snapshot.Select(item => EvaluateOne(evaluator, item.Name)),
                ];
                return Task.FromResult(Result<IReadOnlyList<ValueEvaluationDto>>.Success(results));
            },
            ct);
    }

    /// <summary>导出方案文档 JSON。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<string>> ExportAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "export-value-library",
            token =>
            {
                token.ThrowIfCancellationRequested();
                lock (_sync)
                {
                    var document = new ValueSetDocument(
                        ValueSetDocument.CurrentSchemaVersion,
                        [.. _categories],
                        new Dictionary<string, string>(_itemCategories, StringComparer.Ordinal),
                        [.. _items]);
                    return Task.FromResult(Result<string>.Success(document.ToJson()));
                }
            },
            ct);

    /// <summary>导入方案文档（校验版本与结构）；成功时替换当前值库并返回导入条目数。</summary>
    /// <param name="command">导入命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<int>> ImportAsync(ImportValueSetCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "import-value-library",
            token =>
            {
                token.ThrowIfCancellationRequested();
                ValueSetDocument document;
                try
                {
                    document = ValueSetDocument.FromJson(command.Json ?? string.Empty);
                }
                catch (FormatException ex)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_document", ex.Message));
                }

                if (document.Items.Any(item => item is null))
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_document", "方案包含空值定义。"));
                }

                var duplicate = document.Items.GroupBy(item => item.Name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
                if (duplicate is not null)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_document", $"方案中存在重复值名称「{duplicate.Key}」。"));
                }

                foreach (var group in document.Items.OfType<ExpressionValueItem>().GroupBy(item => item.Name, StringComparer.Ordinal))
                {
                    var expression = group.First();
                    var evaluator = new ValueSetEvaluator(document.Items, []);
                    try
                    {
                        evaluator.Evaluate(expression.Name);
                    }
                    catch (FormatException ex)
                    {
                        throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_document", $"表达式「{expression.Name}」非法：{ex.Message}"));
                    }
                }

                lock (_sync)
                {
                    _items.Clear();
                    _items.AddRange(document.Items);
                    _categories.Clear();
                    _categories.AddRange(document.Categories ?? []);
                    _itemCategories.Clear();
                    if (document.ItemCategories is not null)
                    {
                        foreach (var (name, category) in document.ItemCategories)
                        {
                            _itemCategories[name] = category;
                        }
                    }
                }

                return Task.FromResult(Result<int>.Success(document.Items.Count));
            },
            ct);
    }

    private List<ValueItem> ReplacePreview(string name, ValueItem replacement)
    {
        var preview = new List<ValueItem>(_items.Count + 1);
        var replaced = false;
        foreach (var item in _items)
        {
            if (string.Equals(item.Name, name, StringComparison.Ordinal))
            {
                preview.Add(replacement);
                replaced = true;
            }
            else
            {
                preview.Add(item);
            }
        }

        if (!replaced)
        {
            preview.Add(replacement);
        }

        return preview;
    }

    private static void ValidateDefinition(ValueItem item, IReadOnlyList<ValueItem> all)
    {
        if (string.IsNullOrWhiteSpace(item.Name))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_name", "值名称不能为空。"));
        }

        if (item is ExpressionValueItem { Expression: null or "" })
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_expression", "表达式不能为空。"));
        }

        if (item is LiteralValueItem { Content: null } literal)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_literal", $"简单值「{literal.Name}」的内容不能为空。"));
        }

        if (item is PacketValueItem { Length: <= 0 })
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_packet_item", "封包取值长度必须大于 0。"));
        }

        if (item is PacketValueItem { Offset: < 0 })
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_packet_item", "封包取值偏移不能为负。"));
        }

        if (item is not ExpressionValueItem and not LiteralValueItem)
        {
            return;
        }

        var evaluator = new ValueSetEvaluator(all, []);
        try
        {
            evaluator.Evaluate(item.Name);
        }
        catch (FormatException ex)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_definition", $"值定义「{item.Name}」非法：{ex.Message}"));
        }
    }

    private static ValueEvaluationDto EvaluateOne(ValueSetEvaluator evaluator, string name)
    {
        try
        {
            var read = evaluator.Evaluate(name);
            return new ValueEvaluationDto(name, Success: true, read.CopyText, read.Display);
        }
        catch (FormatException ex)
        {
            return new ValueEvaluationDto(name, Success: false, Error: ex.Message);
        }
    }

    private static ValueItem FromDto(ValueItemDto dto)
    {
        var name = (dto.Name ?? string.Empty).Trim();
        var kind = (dto.Kind ?? string.Empty).Trim().ToLowerInvariant();
        if (name.Length == 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_name", "值名称不能为空。"));
        }

        var valueKind = ParseValueKind(dto.ValueKind);
        return kind switch
        {
            "packet" => new PacketValueItem(name, dto.Offset, dto.Length, valueKind),
            "literal" => new LiteralValueItem(name, valueKind, dto.Content ?? string.Empty),
            "expression" => new ExpressionValueItem(name, dto.Expression ?? string.Empty),
            _ => throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_kind", $"不支持的值定义类型：{dto.Kind}（可用 packet / literal / expression）。")),
        };
    }

    private static ValueItemDto ToDto(ValueItem item) => item switch
    {
        PacketValueItem packet => new ValueItemDto(packet.Name, "packet", packet.Offset, packet.Length, packet.Kind.ToString().ToLowerInvariant()),
        LiteralValueItem literal => new ValueItemDto(literal.Name, "literal", ValueKind: literal.Kind.ToString().ToLowerInvariant(), Content: literal.Content),
        ExpressionValueItem expression => new ValueItemDto(expression.Name, "expression", Expression: expression.Expression),
        _ => new ValueItemDto(item.Name, "unknown"),
    };

    private static PacketValueKind ParseValueKind(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return PacketValueKind.Integer;
        }

        if (!Enum.TryParse<PacketValueKind>(text.Trim(), ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.values.invalid_value_kind", $"不支持的数据类型：{text}（可用 integer / float / bytearray / text）。"));
        }

        return kind;
    }
}
