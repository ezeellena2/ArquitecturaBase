using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal static class ExternalSqlGuard
{
    internal static bool Allows(string sql, IReadOnlySet<string> described)
    {
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > 6000 || sql.Contains('\0'))
        {
            return false;
        }

        using var input = new StringReader(sql);
        var script = new TSql160Parser(initialQuotedIdentifiers: true).Parse(input, out var errors);
        if (errors.Count != 0 || script is not TSqlScript { Batches: [{ Statements: [SelectStatement query] }] }
            || query.Into != null || query.On != null || query.OptimizerHints.Count > 0 || query.ComputeClauses.Count > 0
            || query.WithCtesAndXmlNamespaces is { XmlNamespaces: not null } or { ChangeTrackingContext: not null })
        {
            return false;
        }

        var visitor = new ReadOnlyVisitor(described);
        // ScriptDom visits the main query first by default. Only expose aliases after validating their source.
        query.WithCtesAndXmlNamespaces?.Accept(visitor);
        query.QueryExpression.Accept(visitor);
        return visitor.Valid && visitor.HasSource;
    }

    // A label must not carry a phone, price, URL or another answer supplied by the model.
    private static bool SafeLabel(string? label) => label is null ||
        label.Length is > 0 and <= 80 && label.Count(char.IsDigit) <= 4 &&
        label.All(c => char.IsLetterOrDigit(c) || c is ' ' or '_' or '-' or '%' or '(' or ')');

    private sealed class ProjectionVisitor : TSqlFragmentVisitor
    {
        public bool DependsOnData { get; private set; }
        public bool Valid { get; private set; } = true;

        public override void Visit(ColumnReferenceExpression node) => DependsOnData = true;

        // A comparison in the condition alone cannot justify an amount supplied in the result.
        // Keep the conventional conditional aggregates (0/1) and NULL fallbacks.
        public override void ExplicitVisit(SearchedCaseExpression node) =>
            CheckBranches(node.WhenClauses.Select(c => c.ThenExpression).Append(node.ElseExpression));

        public override void ExplicitVisit(SimpleCaseExpression node) =>
            CheckBranches(node.WhenClauses.Select(c => c.ThenExpression).Append(node.ElseExpression));

        public override void ExplicitVisit(IIfCall node) => CheckBranches([node.ThenExpression, node.ElseExpression]);

        private void CheckBranches(IEnumerable<ScalarExpression?> branches)
        {
            foreach (var branch in branches)
            {
                if (branch is null or NullLiteral) continue;
                if (branch is IntegerLiteral { Value: "0" or "1" })
                {
                    DependsOnData = true;
                    continue;
                }
                var value = new ProjectionVisitor();
                branch.Accept(value);
                Valid &= value.Valid && value.DependsOnData;
                DependsOnData |= value.DependsOnData;
            }
        }

        public override void Visit(FunctionCall node)
        {
            if (node.FunctionName.Value.Equals("COUNT", StringComparison.OrdinalIgnoreCase) ||
                node.FunctionName.Value.Equals("COUNT_BIG", StringComparison.OrdinalIgnoreCase)) DependsOnData = true;
        }

        public override void Visit(StringLiteral node) =>
            Valid &= node.Value.Length <= 48 && node.Value.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')
                && node.Value.Count(char.IsDigit) <= 4;
    }

    private sealed class ReadOnlyVisitor(IReadOnlySet<string> described) : TSqlFragmentVisitor
    {
        private readonly HashSet<string> aliases = new(StringComparer.Ordinal);
        private static readonly HashSet<string> functions = new((
            "COUNT COUNT_BIG SUM AVG MIN MAX ABS ROUND FLOOR CEILING POWER SQRT SIGN STDEV VAR " +
            "YEAR MONTH DAY GETDATE SYSDATETIME DATEADD DATEDIFF DATEDIFF_BIG DATEPART DATENAME DATEFROMPARTS EOMONTH " +
            "UPPER LOWER LEN LTRIM RTRIM TRIM REPLACE SUBSTRING CHARINDEX LEFT RIGHT CONCAT CONCAT_WS ISNULL " +
            "ROW_NUMBER DENSE_RANK RANK NTILE LAG LEAD FIRST_VALUE LAST_VALUE STRING_AGG GROUPING GROUPING_ID " +
            "ISNUMERIC ISDATE IIF CHOOSE").Split(' '), StringComparer.OrdinalIgnoreCase);

        public bool Valid { get; private set; } = true;
        public bool HasSource { get; private set; }

        // An unqualified name may only refer to a previously validated CTE.
        public override void ExplicitVisit(CommonTableExpression node)
        {
            base.ExplicitVisit(node);
            aliases.Add(node.ExpressionName.Value);
        }

        public override void Visit(TSqlFragment node)
        {
            switch (node)
            {
                case SelectScalarExpression projection:
                    var dependency = new ProjectionVisitor();
                    projection.Expression.Accept(dependency);
                    Valid &= dependency.Valid && dependency.DependsOnData && SafeLabel(projection.ColumnName?.Value);
                    break;
                case NamedTableReference table:
                    var parts = table.SchemaObject.Identifiers;
                    if (parts.Count == 1 && aliases.Contains(parts[0].Value))
                    {
                        break;
                    }

                    Valid &= parts.Count == 2 && !parts.Any(part => part.Value.Contains('.'))
                        && described.Contains($"{parts[0].Value}.{parts[1].Value}")
                        && table.TableHints.Count == 0 && table.TemporalClause == null;
                    HasSource = true;
                    break;
                case FunctionCall call:
                    Valid &= call.CallTarget == null && functions.Contains(call.FunctionName.Value);
                    break;
                case ColumnReferenceExpression column:
                    Valid &= column.MultiPartIdentifier?.Identifiers.Count is not > 3;
                    break;
                case TableReference and not (QualifiedJoin or UnqualifiedJoin or QueryDerivedTable or JoinParenthesisTableReference):
                case ScalarExpression and not (Literal or CaseExpression or NullIfExpression or CoalesceExpression or IIfCall
                    or ConvertCall or TryConvertCall or CastCall or TryCastCall or LeftFunctionCall or RightFunctionCall
                    or ScalarSubquery or ParenthesisExpression or BinaryExpression or UnaryExpression
                    or ParameterlessCall { ParameterlessCallType: ParameterlessCallType.CurrentTimestamp }):
                case SelectSetVariable or TableHint or ForClause or UserDataTypeReference:
                case TSqlStatement and not SelectStatement:
                    Valid = false;
                    break;
            }
        }
    }
}
