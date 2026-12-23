using System.Linq.Expressions;
using System.Reflection;
using ArquitecturaBase.Application.Common.Pagination;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace ArquitecturaBase.Infrastructure.Persistence.Extensions;

public static class QueryableExtensions
{
    private static readonly MethodInfo LateralizeStepMethod =
        typeof(QueryableExtensions).GetMethod(nameof(LateralizeStep), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly MethodInfo QueryableWhereMethod =
        typeof(Queryable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == nameof(Queryable.Where)
                && method.GetParameters() is [_, { ParameterType: { IsGenericType: true } predicateType }]
                && predicateType.GetGenericArguments()[0].GetGenericArguments().Length == 2);

    private static readonly MethodInfo QueryableTakeMethod =
        typeof(Queryable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == nameof(Queryable.Take)
                && method.GetParameters() is [_, { ParameterType: var countType }]
                && countType == typeof(int));

    private static readonly MethodInfo QueryableDefaultIfEmptyMethod =
        typeof(Queryable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.Name == nameof(Queryable.DefaultIfEmpty)
                && method.GetParameters().Length == 1);

    /// <summary>
    /// Ordena por un campo de la lista blanca (sin distinguir mayúsculas) con la regla de todas las tablas (OT1-C, 2026-11-22):
    /// lo vacío va al final en los dos sentidos; un enum (un estado, un tipo) ordena por su valor, que es el orden en que se
    /// declaró, también si se guarda como texto; un campo con varias claves se declara con un tipo anónimo
    /// (<c>row =&gt; new { row.Prefix, row.Number }</c>) y queda vacío si le falta alguna; en una celda vacía todas sus claves son
    /// nulas, para que las filas vacías empaten y sigan el orden de siempre. Con el mismo valor, las filas siguen
    /// el orden de siempre de la lista (<paramref name="defaultSort"/>) y al final <paramref name="tieBreaker"/>, que debe ser
    /// una clave única: sin desempate, dos páginas consecutivas (cada una un LIMIT/OFFSET independiente) pueden repetir o
    /// saltear filas. Sin orden pedido, usa <paramref name="defaultSort"/>. Un campo fuera de la lista es un error de
    /// programación: el validador de la consulta ya tuvo que rechazarlo.
    /// </summary>
    public static IQueryable<T> ApplySort<T>(
        this IQueryable<T> query,
        SortDescriptor? sort,
        IReadOnlyDictionary<string, Expression<Func<T, object?>>> sortableFields,
        SortDescriptor defaultSort,
        Expression<Func<T, object?>> tieBreaker)
    {
        ArgumentNullException.ThrowIfNull(sortableFields);
        ArgumentNullException.ThrowIfNull(defaultSort);

        // Pedir el mismo campo del orden de siempre no lo repite: manda el sentido pedido.
        SortKey<T>[] usual = sort is not null && string.Equals(sort.Field, defaultSort.Field, StringComparison.OrdinalIgnoreCase)
            ? []
            : [new SortKey<T>(Field(sortableFields, defaultSort.Field), defaultSort.Descending)];

        return query.ApplySortWithDefaultOrder(sort, sortableFields, usual, tieBreaker);
    }

    /// <summary>
    /// Como <c>ApplySort</c>, para un listado cuyo orden de siempre tiene varias claves (<paramref name="defaultOrder"/>):
    /// se usa sin orden pedido y para desempatar uno pedido, antes de <paramref name="tieBreaker"/>.
    /// </summary>
    public static IQueryable<T> ApplySortWithDefaultOrder<T>(
        this IQueryable<T> query,
        SortDescriptor? sort,
        IReadOnlyDictionary<string, Expression<Func<T, object?>>> sortableFields,
        IReadOnlyList<SortKey<T>> defaultOrder,
        Expression<Func<T, object?>> tieBreaker)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(sortableFields);
        ArgumentNullException.ThrowIfNull(defaultOrder);
        ArgumentNullException.ThrowIfNull(tieBreaker);

        IReadOnlyList<SortKey<T>> keys = sort is null
            ? defaultOrder
            : [new SortKey<T>(Field(sortableFields, sort.Field), sort.Descending), .. defaultOrder];

        // PostgreSQL (the only database of the template) already puts NULL last in an ASC: there an extra «is null» term is
        // only needed in a DESC or for a field with several keys, and it would repeat the key, which may be a subquery.
        var nullsLastWhenAscending = query.Provider is IAsyncQueryProvider;
        var rootParameter = Expression.Parameter(typeof(T), "row");
        var normalizedKeys = keys
            .Select(key => (Body: ParameterRebinder.Replace(key.Key.Body, key.Key.Parameters[0], rootParameter), key.Descending))
            .ToArray();
        var normalizedTieBreaker = ParameterRebinder.Replace(tieBreaker.Body, tieBreaker.Parameters[0], rootParameter);

        return ApplyCore<T, T>(query, rootParameter, rootParameter, normalizedKeys, normalizedTieBreaker, nullsLastWhenAscending);
    }

    /// <summary>
    /// Cuenta el total y trae solo la página pedida (Skip/Take). Page y PageSize fuera de rango son un
    /// error de programación (el validador de la consulta ya tuvo que rechazarlos): se rechazan acá para
    /// no llegar a Postgres como un OFFSET negativo o desbordado.
    /// </summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query,
        PagedRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.PageSize, 1);
        // Defensa en profundidad: si alguien se salta el validador, evita que (Page - 1) * PageSize desborde int.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Page, int.MaxValue / request.PageSize);

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<T>(items, request.Page, request.PageSize, totalCount);
    }

    // EC-3: When an EF Core query orders by a nullable scalar subquery descending (or inside a multi-part key), emitting both
    // «subquery IS NULL» and «subquery DESC» in ORDER BY would evaluate the correlated subquery twice per row. Lateralizing the
    // subquery once via SelectMany(Take(1).DefaultIfEmpty()) produces a single LEFT JOIN LATERAL in SQL while keeping a single
    // outer SELECT and FROM (preserving FormRecordNavigationSql).
    private static IQueryable<T> ApplyCore<TCurrent, T>(
        IQueryable<TCurrent> currentQuery,
        ParameterExpression currentParameter,
        Expression rootAccess,
        (Expression Body, bool Descending)[] keys,
        Expression tieBreakerBody,
        bool nullsLastWhenAscending)
    {
        if (nullsLastWhenAscending && FindRepeatableSubquery(keys, currentParameter) is { } subquery)
        {
            return (IQueryable<T>)LateralizeStepMethod
                .MakeGenericMethod(typeof(TCurrent), subquery.Type, typeof(T))
                .Invoke(null, [currentQuery, currentParameter, rootAccess, keys, tieBreakerBody, subquery, nullsLastWhenAscending])!;
        }

        IOrderedQueryable<TCurrent>? ordered = null;
        foreach (var (body, descending) in keys)
        {
            ordered = OrderBy(currentQuery, ordered, currentParameter, body, descending, nullsLastWhenAscending);
        }

        var tieBreaker = Lambda<TCurrent>(tieBreakerBody, currentParameter);
        var finalOrdered = ordered is null ? currentQuery.OrderBy(tieBreaker) : ordered.ThenBy(tieBreaker);

        return typeof(TCurrent) == typeof(T)
            ? (IQueryable<T>)finalOrdered
            : finalOrdered.Select(Expression.Lambda<Func<TCurrent, T>>(rootAccess, currentParameter));
    }

    private static IQueryable<T> LateralizeStep<TCurrent, TElement, T>(
        IQueryable<TCurrent> currentQuery,
        ParameterExpression currentParameter,
        Expression rootAccess,
        (Expression Body, bool Descending)[] keys,
        Expression tieBreakerBody,
        MethodCallExpression subquery,
        bool nullsLastWhenAscending)
    {
        var source = subquery.Arguments[0];
        if (subquery.Arguments.Count == 2)
        {
            source = Expression.Call(QueryableWhereMethod.MakeGenericMethod(typeof(TElement)), source, subquery.Arguments[1]);
        }

        var taken = Expression.Call(QueryableTakeMethod.MakeGenericMethod(typeof(TElement)), source, Expression.Constant(1));
        var lateralSource = Expression.Call(QueryableDefaultIfEmptyMethod.MakeGenericMethod(typeof(TElement)), taken);
        var collectionSelector = Expression.Lambda<Func<TCurrent, IEnumerable<TElement>>>(lateralSource, currentParameter);

        var nextQuery = currentQuery.SelectMany(
            collectionSelector,
            (row, key) => new SortCarrier<TCurrent, TElement> { Row = row, Key = key! });

        var nextParameter = Expression.Parameter(typeof(SortCarrier<TCurrent, TElement>), "carrier");
        var rowProperty = Expression.Property(nextParameter, nameof(SortCarrier<TCurrent, TElement>.Row));
        var keyProperty = Expression.Property(nextParameter, nameof(SortCarrier<TCurrent, TElement>.Key));

        var nextKeys = keys
            .Select(key => (Body: SubqueryRebinder.Replace(key.Body, subquery, keyProperty, currentParameter, rowProperty), key.Descending))
            .ToArray();
        var nextTieBreaker = ParameterRebinder.Replace(tieBreakerBody, currentParameter, rowProperty);
        var nextRootAccess = ParameterRebinder.Replace(rootAccess, currentParameter, rowProperty);

        return ApplyCore<SortCarrier<TCurrent, TElement>, T>(
            nextQuery, nextParameter, nextRootAccess, nextKeys, nextTieBreaker, nullsLastWhenAscending);
    }

    private static MethodCallExpression? FindRepeatableSubquery(
        (Expression Body, bool Descending)[] keys,
        ParameterExpression currentParameter)
    {
        foreach (var (body, descending) in keys)
        {
            var parts = Parts(body);
            if (!descending && parts.Length <= 1)
            {
                continue;
            }

            foreach (var part in parts)
            {
                if (!CanBeEmpty(part))
                {
                    continue;
                }

                if (SubqueryFinder.Find(part, currentParameter) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static Expression<Func<T, object?>> Field<T>(IReadOnlyDictionary<string, Expression<Func<T, object?>>> sortableFields, string field) =>
        sortableFields.FirstOrDefault(candidate => string.Equals(candidate.Key, field, StringComparison.OrdinalIgnoreCase)).Value
        ?? throw new InvalidOperationException($"'{field}' is not in the sort whitelist.");

    // One field may be several keys (an anonymous type). It is empty when any of them is null, and an empty field goes last
    // in both directions: Postgres alone would put NULL first in a DESC.
    private static IOrderedQueryable<T> OrderBy<T>(
        IQueryable<T> query,
        IOrderedQueryable<T>? ordered,
        ParameterExpression parameter,
        Expression body,
        bool descending,
        bool nullsLastWhenAscending)
    {
        var parts = Parts(body);
        var empty = parts.Where(CanBeEmpty)
            .Select(part => (Expression)Expression.Equal(part, Expression.Constant(null, part.Type)))
            .Aggregate((Expression?)null, (all, next) => all is null ? next : Expression.OrElse(all, next));
        if (empty is not null && (descending || parts.Length > 1 || !nullsLastWhenAscending))
        {
            ordered = Then(query, ordered, Lambda<T>(empty, parameter), descending: false);
        }

        foreach (var part in parts)
        {
            ordered = Then(query, ordered, Lambda<T>(Ordinal(part), parameter), descending);
        }

        return ordered ?? throw new InvalidOperationException("A sort key has no parts.");
    }

    private static IOrderedQueryable<T> Then<T>(IQueryable<T> query, IOrderedQueryable<T>? ordered, Expression<Func<T, object?>> key, bool descending) =>
        ordered is null
            ? descending ? query.OrderByDescending(key) : query.OrderBy(key)
            : descending ? ordered.ThenByDescending(key) : ordered.ThenBy(key);

    private static Expression[] Parts(Expression body)
    {
        var unwrapped = body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert ? convert.Operand : body;

        return unwrapped is NewExpression { Members: not null } anonymous ? [.. anonymous.Arguments] : [unwrapped];
    }

    private static bool CanBeEmpty(Expression part) => !part.Type.IsValueType || Nullable.GetUnderlyingType(part.Type) is not null;

    /// <summary>
    /// The rows that meet any of these conditions, such as the states chosen in a filter that accepts several. With one, it is the
    /// plain <c>Where</c>; without any, nothing is taken out.
    /// </summary>
    public static IQueryable<T> WhereAny<T>(this IQueryable<T> query, IReadOnlyCollection<Expression<Func<T, bool>>> conditions)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(conditions);
        if (conditions.Count == 0)
        {
            return query;
        }

        var row = Expression.Parameter(typeof(T), "row");
        var any = conditions.Select(condition => ParameterRebinder.Replace(condition.Body, condition.Parameters[0], row)).Aggregate(Expression.OrElse);

        return query.Where(Expression.Lambda<Func<T, bool>>(any, row));
    }

    // An enum orders by its value, the order it was declared in, with a CASE: stored as text, the column alone would sort
    // its English names alphabetically.
    private static Expression Ordinal(Expression part)
    {
        var type = Nullable.GetUnderlyingType(part.Type) ?? part.Type;
        if (!type.IsEnum)
        {
            return part;
        }

        var values = Enum.GetValues(type);
        Expression ordinal = Expression.Constant(values.Length);
        for (var index = values.Length - 1; index >= 0; index--)
        {
            ordinal = Expression.Condition(Expression.Equal(part, Expression.Constant(values.GetValue(index), part.Type)), Expression.Constant(index), ordinal);
        }

        return ordinal;
    }

    private static Expression<Func<T, object?>> Lambda<T>(Expression body, ParameterExpression parameter) =>
        Expression.Lambda<Func<T, object?>>(body.Type == typeof(object) ? body : Expression.Convert(body, typeof(object)), parameter);

    private sealed class SortCarrier<TRow, TKey>
    {
        public TRow Row { get; init; } = default!;
        public TKey Key { get; init; } = default!;
    }

    private sealed class ParameterRebinder(ParameterExpression source, Expression replacement) : ExpressionVisitor
    {
        public static Expression Replace(Expression expression, ParameterExpression source, Expression replacement) =>
            source == replacement ? expression : new ParameterRebinder(source, replacement).Visit(expression);

        protected override Expression VisitParameter(ParameterExpression node) => node == source ? replacement : base.VisitParameter(node);
    }

    private sealed class SubqueryRebinder(
        MethodCallExpression target,
        Expression targetReplacement,
        ParameterExpression sourceParameter,
        Expression parameterReplacement) : ExpressionVisitor
    {
        public static Expression Replace(
            Expression expression,
            MethodCallExpression target,
            Expression targetReplacement,
            ParameterExpression sourceParameter,
            Expression parameterReplacement) =>
            new SubqueryRebinder(target, targetReplacement, sourceParameter, parameterReplacement).Visit(expression)!;

        public override Expression? Visit(Expression? node) => node == target ? targetReplacement : base.Visit(node);

        protected override Expression VisitParameter(ParameterExpression node) =>
            node == sourceParameter ? parameterReplacement : base.VisitParameter(node);
    }

    private sealed class SubqueryFinder(ParameterExpression rootParameter) : ExpressionVisitor
    {
        private MethodCallExpression? _found;

        public static MethodCallExpression? Find(Expression expression, ParameterExpression rootParameter)
        {
            var finder = new SubqueryFinder(rootParameter);
            finder.Visit(expression);
            return finder._found;
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (_found is not null)
            {
                return node;
            }

            // Take(1).DefaultIfEmpty() has the same meaning as FirstOrDefault with an optional predicate.
            // A nested lambda may bind parameters that cannot be moved into the lateral query.
            if (node.Method.DeclaringType == typeof(Queryable)
                && node.Method.Name == nameof(Queryable.FirstOrDefault)
                && node.Arguments is [_] or [_, UnaryExpression { NodeType: ExpressionType.Quote }]
                && CanBeEmpty(node)
                && ParameterDetector.Contains(node, rootParameter))
            {
                _found = node;
                return node;
            }

            return base.VisitMethodCall(node);
        }

        protected override Expression VisitLambda<T>(Expression<T> node) => node;
    }

    private sealed class ParameterDetector(ParameterExpression target) : ExpressionVisitor
    {
        private bool _found;

        public static bool Contains(Expression expression, ParameterExpression target)
        {
            var detector = new ParameterDetector(target);
            detector.Visit(expression);
            return detector._found;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == target)
            {
                _found = true;
            }

            return base.VisitParameter(node);
        }
    }
}
