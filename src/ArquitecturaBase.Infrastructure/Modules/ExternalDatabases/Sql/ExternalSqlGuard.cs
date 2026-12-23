using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal static class ExternalSqlGuard
{
    internal static bool Allows(string sql, IReadOnlySet<string> described)
    {
        if (string.IsNullOrWhiteSpace(sql) || sql.Contains('\0'))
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

    /// <summary>The query of a module is reviewed code, so it uses what it needs. It only has to be one read.</summary>
    internal static bool IsOneRead(string sql)
    {
        using var input = new StringReader(sql);
        var script = new TSql160Parser(initialQuotedIdentifiers: true).Parse(input, out var errors);
        return errors.Count == 0 && script is TSqlScript { Batches: [{ Statements: [SelectStatement { Into: null }] }] };
    }

    // Only the source and the operation affect authorization. SQL labels and values are data.
    private sealed class ReadOnlyVisitor(IReadOnlySet<string> described) : TSqlFragmentVisitor
    {
        private readonly HashSet<string> aliases = new(StringComparer.Ordinal);
        private static readonly HashSet<string> functions = new((
            "COUNT COUNT_BIG SUM AVG MIN MAX ABS ROUND FLOOR CEILING POWER SQRT SIGN STDEV VAR " +
            "YEAR MONTH DAY GETDATE SYSDATETIME DATEADD DATEDIFF DATEDIFF_BIG DATEPART DATENAME DATEFROMPARTS EOMONTH " +
            "UPPER LOWER LEN LTRIM RTRIM TRIM REPLACE SUBSTRING CHARINDEX LEFT RIGHT CONCAT CONCAT_WS ISNULL " +
            "ROW_NUMBER DENSE_RANK RANK NTILE LAG LEAD FIRST_VALUE LAST_VALUE STRING_AGG GROUPING GROUPING_ID " +
            "ISNUMERIC ISDATE IIF CHOOSE SQUARE LOG LOG10 EXP PI SIN COS TAN ASIN ACOS ATAN ATN2 DEGREES RADIANS " +
            "VARP STDEVP CUME_DIST PERCENT_RANK PERCENTILE_CONT PERCENTILE_DISC CHAR ASCII NCHAR UNICODE REVERSE " +
            "STUFF SPACE REPLICATE TRANSLATE DATALENGTH PATINDEX DIFFERENCE SOUNDEX STR QUOTENAME FORMAT " +
            "GETUTCDATE SYSUTCDATETIME SYSDATETIMEOFFSET DATETIMEFROMPARTS DATETIME2FROMPARTS TIMEFROMPARTS " +
            "DATETRUNC DATE_BUCKET SWITCHOFFSET TODATETIMEOFFSET GREATEST LEAST STRING_ESCAPE ISJSON JSON_VALUE JSON_QUERY").Split(' '), StringComparer.OrdinalIgnoreCase);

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
