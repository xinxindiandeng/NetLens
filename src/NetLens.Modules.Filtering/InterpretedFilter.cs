namespace NetLens.Modules.Filtering;

using NetLens.Kernel.Contracts;

/// <summary>解释执行过滤器（AOT 友好，无动态代码生成）：对 AST 逐节点求值。</summary>
internal sealed class InterpretedFilter : ICompiledFilter
{
    private readonly FilterExpression _root;
    private readonly FilterFieldRegistry _fields;

    public InterpretedFilter(string expression, FilterExpression root, FilterFieldRegistry fields, IReadOnlySet<string> referencedFields)
    {
        Expression = expression;
        _root = root;
        _fields = fields;
        ReferencedFields = referencedFields;
    }

    /// <inheritdoc />
    public string Expression { get; }

    /// <inheritdoc />
    public IReadOnlySet<string> ReferencedFields { get; }

    /// <inheritdoc />
    public bool Matches(in FilterEvalContext ctx) => Evaluate(_root, ctx);

    private bool Evaluate(FilterExpression expression, in FilterEvalContext ctx)
    {
        switch (expression)
        {
            case AndExpr and:
                return Evaluate(and.Left, ctx) && Evaluate(and.Right, ctx);
            case OrExpr or:
                return Evaluate(or.Left, ctx) || Evaluate(or.Right, ctx);
            case NotExpr not:
                return !Evaluate(not.Operand, ctx);
            case CompareExpr compare:
                return EvaluateCompare(compare, ctx);
            case SetExpr set:
                return EvaluateSet(set, ctx);
            default:
                return false;
        }
    }

    private bool EvaluateCompare(CompareExpr compare, in FilterEvalContext ctx)
    {
        if (!_fields.TryResolve(compare.Field, out _, out var accessor) || !accessor(ctx, out var values))
        {
            return false;
        }

        if (values.Count == 1)
        {
            return FilterComparer.Matches(values.First, compare.Op, compare.Value);
        }

        if (compare.Op == CompareOperator.Ne)
        {
            for (var i = 0; i < values.Count; i++)
            {
                if (FilterComparer.Matches(values[i], CompareOperator.Eq, compare.Value))
                {
                    return false;
                }
            }

            return true;
        }

        for (var i = 0; i < values.Count; i++)
        {
            if (FilterComparer.Matches(values[i], compare.Op, compare.Value))
            {
                return true;
            }
        }

        return false;
    }

    private bool EvaluateSet(SetExpr set, in FilterEvalContext ctx)
    {
        if (!_fields.TryResolve(set.Field, out _, out var accessor) || !accessor(ctx, out var values))
        {
            return false;
        }

        var any = false;
        for (var i = 0; i < values.Count && !any; i++)
        {
            for (var j = 0; j < set.Values.Count; j++)
            {
                if (FilterComparer.AreEqual(values[i], set.Values[j]))
                {
                    any = true;
                    break;
                }
            }
        }

        return set.Op == SetOperator.In ? any : !any;
    }
}
