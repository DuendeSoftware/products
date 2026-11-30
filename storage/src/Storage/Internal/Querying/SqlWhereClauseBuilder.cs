// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Data.Common;
using System.Globalization;
using System.Text;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// Visitor that translates query expression trees to SQL WHERE clauses with parameterized EXISTS subqueries.
/// All values are parameterized to prevent SQL injection.
/// </summary>
internal sealed class SqlWhereClauseBuilder : IQueryExpressionVisitor<string>
{
    /// <summary>The maximum number of nested <see cref="LinkExistsExpression"/> levels allowed.</summary>
    private const int MaxLinkNestingDepth = 4;

    private readonly string _schemaName;
    private readonly DbCommand _command;
    private readonly ISqlDialect _dialect;
    private readonly string _alias;
    private readonly StorageTableNames _tableNames;
    private readonly EntityType? _queriedEntityType;
    private readonly int _depth;
    private readonly string _qualifiedSearchValues;
    private int _parameterCounter;
    private int _subqueryCounter;

    /// <summary>
    /// Creates a builder for the outer (top-level) query, with the default <c>v</c> alias for the queried entity.
    /// </summary>
    public SqlWhereClauseBuilder(string schemaName, DbCommand command, ISqlDialect dialect)
        : this(schemaName, command, dialect, tableNames: null, queriedEntityType: null)
    {
    }

    /// <summary>
    /// Creates a builder for the outer (top-level) query, with the default <c>v</c> alias for the queried entity,
    /// optionally supplying the table names needed to compile <see cref="LinkExistsExpression"/> and the entity
    /// type being queried, used to validate a link filter's direction against it.
    /// </summary>
    public SqlWhereClauseBuilder(string schemaName, DbCommand command, ISqlDialect dialect, StorageTableNames? tableNames, EntityType? queriedEntityType)
        : this(schemaName, command, dialect, "v", tableNames, queriedEntityType, depth: 0, parameterCounter: 0, subqueryCounter: 0)
    {
    }

    /// <summary>
    /// Creates a nested builder, used when compiling a <see cref="LinkExistsExpression"/>'s linked filter, that
    /// shares the parent's parameter and subquery counters and uses the linked entity's alias.
    /// </summary>
    private SqlWhereClauseBuilder(
        string schemaName,
        DbCommand command,
        ISqlDialect dialect,
        string alias,
        StorageTableNames? tableNames,
        EntityType? queriedEntityType,
        int depth,
        int parameterCounter,
        int subqueryCounter)
    {
        _schemaName = schemaName;
        _command = command;
        _dialect = dialect;
        _alias = alias;
        _tableNames = tableNames ?? DefaultTableNames(schemaName, dialect);
        _queriedEntityType = queriedEntityType;
        _depth = depth;
        _parameterCounter = parameterCounter;
        _subqueryCounter = subqueryCounter;
        _qualifiedSearchValues = $"{dialect.QuoteIdentifier(schemaName)}.{dialect.QuoteIdentifier("search_values")}";
    }

    /// <summary>The number of parameters added so far, used to seed a nested builder's counter.</summary>
    public int ParameterCounter => _parameterCounter;

    /// <summary>The number of subqueries emitted so far, used to seed a nested builder's counter.</summary>
    public int SubqueryCounter => _subqueryCounter;

    private static StorageTableNames DefaultTableNames(string schemaName, ISqlDialect dialect)
    {
        var schema = dialect.QuoteIdentifier(schemaName);
        return new StorageTableNames(
            $"{schema}.{dialect.QuoteIdentifier("entities")}",
            $"{schema}.{dialect.QuoteIdentifier("entity_links")}");
    }

    /// <summary>
    /// Returns the entity table column name for a system/reserved field path, or null if not a system field.
    /// Throws if the field path is a system field but the field type is not DateTimeField.
    /// </summary>
    private string? GetSystemColumnName(string fieldPath, Field? field)
    {
        if (string.Equals(fieldPath, SystemFields.Created, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fieldPath, SystemFields.CreatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            if (field is not null and not DateTimeField)
            {
                throw new InvalidOperationException($"System field '{fieldPath}' must use DateTimeField, not {field.GetType().Name}.");
            }

            return $"{_alias}.created_at";
        }

        if (string.Equals(fieldPath, SystemFields.LastUpdated, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fieldPath, SystemFields.LastUpdatedAttributeName, StringComparison.OrdinalIgnoreCase))
        {
            if (field is not null and not DateTimeField)
            {
                throw new InvalidOperationException($"System field '{fieldPath}' must use DateTimeField, not {field.GetType().Name}.");
            }

            return $"{_alias}.last_updated_at";
        }

        return null;
    }

    /// <summary>
    /// Returns the item_index condition for a field. Scalar fields use item_index = -1 to hit
    /// the partial index; multi-valued fields use item_index >= 0 to match any array element.
    /// </summary>
    private static string ItemIndexCondition(string alias, Field field) =>
        field.IsMultiValued
            ? $"{alias}.item_index >= 0"
            : $"{alias}.item_index = -1";

    /// <summary>
    /// Converts a field's path to the dialect-specific parameter value (GUID as byte[] for SQLite, Guid for others),
    /// using the field's <see cref="Field.PathId"/> so a case-sensitive field never collides with the
    /// case-insensitive field of the same path.
    /// </summary>
    private object FieldPathToParam(Field field) =>
        _dialect.FieldPathToParameterValue(field.PathId);

    /// <summary>
    /// Converts an already-combined field path (e.g. an array item's full path) and its casing to the
    /// dialect-specific parameter value, for use where no <see cref="Field"/> instance is available.
    /// </summary>
    private static object FieldPathToParam(ISqlDialect dialect, string fieldPath, StringCasing casing) =>
        dialect.FieldPathToParameterValue(StringNormalization.FieldPathId(fieldPath, casing));

    /// <summary>
    /// Builds the WHERE clause for the given expression.
    /// </summary>
    public string BuildWhereClause(IQueryExpression expression)
    {
        var clause = expression switch
        {
            AllExpression all => Visit(all),
            EqualExpression eq => Visit(eq),
            ContainsExpression contains => Visit(contains),
            StartsWithExpression startsWith => Visit(startsWith),
            EndsWithExpression endsWith => Visit(endsWith),
            GreaterThanExpression gt => Visit(gt),
            LessThanExpression lt => Visit(lt),
            GreaterOrEqualExpression gte => Visit(gte),
            LessOrEqualExpression lte => Visit(lte),
            BetweenExpression between => Visit(between),
            InExpression inExpr => Visit(inExpr),
            NotExpression not => Visit(not),
            AndExpression and => Visit(and),
            OrExpression or => Visit(or),
            ArrayFilterExpression arrayFilter => Visit(arrayFilter),
            ArrayContainsExpression arrayContains => Visit(arrayContains),
            PresentExpression present => Visit(present),
            LinkExistsExpression linkExists => Visit(linkExists),
            _ => throw new NotSupportedException($"Expression type {expression.GetType().Name} is not supported.")
        };

        return clause;
    }

    // No filter - match all records
    public string Visit(AllExpression expression) => _dialect.TrueLiteral;

    public string Visit(EqualExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;
        var (columnName, paramValue) = GetValueColumnAndParameter(value);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var valueParam = AddParameter($"value_{_parameterCounter}", paramValue);
            _parameterCounter++;
            return $"{systemColumn} = {valueParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var valueParam2 = AddParameter($"value_{_parameterCounter}", paramValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} = {valueParam2}
            )
            """;
    }

    public string Visit(ContainsExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        var paramIndex = 0;
        string AddPatternParam(object v) => AddParameter($"value_{_parameterCounter}_{paramIndex++}", v);
        var predicate = _dialect.BuildPatternPredicate($"sv{subqueryId}.string_value", PatternMatchKind.Contains, value, negate: false, AddPatternParam);
        _parameterCounter++;

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND {predicate}
            )
            """;
    }

    public string Visit(StartsWithExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        var paramIndex = 0;
        string AddPatternParam(object v) => AddParameter($"value_{_parameterCounter}_{paramIndex++}", v);
        var predicate = _dialect.BuildPatternPredicate($"sv{subqueryId}.string_value", PatternMatchKind.StartsWith, value, negate: false, AddPatternParam);
        _parameterCounter++;

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND {predicate}
            )
            """;
    }

    public string Visit(GreaterThanExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;
        var (columnName, paramValue) = GetValueColumnAndParameter(value);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var valueParam = AddParameter($"value_{_parameterCounter}", paramValue);
            _parameterCounter++;
            return $"{systemColumn} > {valueParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var valueParam2 = AddParameter($"value_{_parameterCounter}", paramValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} > {valueParam2}
            )
            """;
    }

    public string Visit(LessThanExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;
        var (columnName, paramValue) = GetValueColumnAndParameter(value);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var valueParam = AddParameter($"value_{_parameterCounter}", paramValue);
            _parameterCounter++;
            return $"{systemColumn} < {valueParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var valueParam2 = AddParameter($"value_{_parameterCounter}", paramValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} < {valueParam2}
            )
            """;
    }

    public string Visit(GreaterOrEqualExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;
        var (columnName, paramValue) = GetValueColumnAndParameter(value);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var valueParam = AddParameter($"value_{_parameterCounter}", paramValue);
            _parameterCounter++;
            return $"{systemColumn} >= {valueParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var valueParam2 = AddParameter($"value_{_parameterCounter}", paramValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} >= {valueParam2}
            )
            """;
    }

    public string Visit(LessOrEqualExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;
        var (columnName, paramValue) = GetValueColumnAndParameter(value);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var valueParam = AddParameter($"value_{_parameterCounter}", paramValue);
            _parameterCounter++;
            return $"{systemColumn} <= {valueParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var valueParam2 = AddParameter($"value_{_parameterCounter}", paramValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} <= {valueParam2}
            )
            """;
    }

    public string Visit(BetweenExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var minValue = expression.Min;
        var maxValue = expression.Max;
        var (columnName, minParamValue) = GetValueColumnAndParameter(minValue);
        var (_, maxParamValue) = GetValueColumnAndParameter(maxValue);

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var minParam = AddParameter($"min_{_parameterCounter}", minParamValue);
            var maxParam = AddParameter($"max_{_parameterCounter}", maxParamValue);
            _parameterCounter++;
            return $"{systemColumn} BETWEEN {minParam} AND {maxParam}";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var minParam2 = AddParameter($"min_{_parameterCounter}", minParamValue);
        var maxParam2 = AddParameter($"max_{_parameterCounter}", maxParamValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} BETWEEN {minParam2} AND {maxParam2}
            )
            """;
    }

    public string Visit(InExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var values = expression.Values;

        var valuesList = new List<object>();
        foreach (var value in values)
        {
            valuesList.Add(value);
        }

        if (valuesList.Count == 0)
        {
            // IN with empty list never matches
            return _dialect.FalseLiteral;
        }

        var systemColumn = GetSystemColumnName(fieldPath, expression.Field);
        if (systemColumn is not null)
        {
            var sysValueParams = new List<string>();
            for (var i = 0; i < valuesList.Count; i++)
            {
                var (_, paramValue) = GetValueColumnAndParameter(valuesList[i]);
                var valueParam = AddParameter($"in_value_{_parameterCounter}_{i}", paramValue);
                sysValueParams.Add(valueParam);
            }

            _parameterCounter++;
            var sysInClause = string.Join(", ", sysValueParams);
            return $"{systemColumn} IN ({sysInClause})";
        }

        var (columnName, _) = GetValueColumnAndParameter(valuesList[0]);
        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));

        // Add parameters for all values
        var valueParams = new List<string>();
        for (var i = 0; i < valuesList.Count; i++)
        {
            var (_, paramValue) = GetValueColumnAndParameter(valuesList[i]);
            var valueParam = AddParameter($"in_value_{_parameterCounter}_{i}", paramValue);
            valueParams.Add(valueParam);
        }

        _parameterCounter++;
        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        var inClause = string.Join(", ", valueParams);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND sv{subqueryId}.{columnName} IN ({inClause})
            )
            """;
    }

    public string Visit(AndExpression expression)
    {
        var parts = new List<string>();
        foreach (var part in expression.Parts)
        {
            var clause = BuildWhereClause(part);
            parts.Add($"({clause})");
        }

        return string.Join(" AND ", parts);
    }

    public string Visit(OrExpression expression)
    {
        var parts = new List<string>();
        foreach (var part in expression.Parts)
        {
            var clause = BuildWhereClause(part);
            parts.Add($"({clause})");
        }

        return string.Join(" OR ", parts);
    }

    public string Visit(ArrayFilterExpression expression)
    {
        var arrayFieldPath = expression.ArrayFieldPath;
        var filter = expression.Filter;

        // Create a scoped builder for array item filters
        var arrayItemBuilder = new ArrayItemSqlBuilder(_schemaName, _command, _dialect, _alias, arrayFieldPath, _parameterCounter, _subqueryCounter);
        var filterClause = arrayItemBuilder.BuildArrayItemFilter(filter);

        // Update counters
        _parameterCounter = arrayItemBuilder.ParameterCounter;
        _subqueryCounter = arrayItemBuilder.SubqueryCounter;

        return filterClause;
    }

    public string Visit(NotExpression expression)
    {
        var innerClause = BuildWhereClause(expression.Inner);
        return $"NOT ({innerClause})";
    }

    public string Visit(EndsWithExpression expression)
    {
        var fieldPath = expression.Field.Path;
        var value = expression.Value;

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        var subqueryId = _subqueryCounter++;
        var itemIndexCond = ItemIndexCondition($"sv{subqueryId}", expression.Field);

        var paramIndex = 0;
        string AddPatternParam(object v) => AddParameter($"value_{_parameterCounter}_{paramIndex++}", v);
        var predicate = _dialect.BuildPatternPredicate($"sv{subqueryId}.string_value", PatternMatchKind.EndsWith, value, negate: false, AddPatternParam);
        _parameterCounter++;

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND {itemIndexCond}
                  AND {predicate}
            )
            """;
    }

    public string Visit(PresentExpression expression)
    {
        var fieldPath = expression.Field.Path;

        // System fields are NOT NULL columns on the entities table, they are always present.
        if (SystemFields.IsSystemField(fieldPath))
        {
            return "1=1";
        }

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;

        if (expression.Field.IsMultiValued)
        {
            // For multi-valued fields, check that at least one array element exists (item_index >= 0)
            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                    WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                      AND sv{subqueryId}.pool_id = {_alias}.pool_id
                      AND sv{subqueryId}.entity_id = {_alias}.entity_id
                      AND sv{subqueryId}.field_path = {fieldPathParam}
                      AND sv{subqueryId}.item_index >= 0
                )
                """;
        }

        // For scalar fields, check that a non-null value exists with item_index = -1
        var columnName = GetColumnNameForFieldType(expression.Field.Type);

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND sv{subqueryId}.item_index = -1
                  AND sv{subqueryId}.{columnName} IS NOT NULL
            )
            """;
    }

    public string Visit(ArrayContainsExpression expression)
    {
        var value = expression.Value;

        var fieldPathParam = AddParameter($"field_path_{_parameterCounter}", FieldPathToParam(expression.Field));
        // The value is already normalized for the field's casing (StringNormalization.Value), so just hash it as-is.
        var guidValue = DeterministicGuidGenerator.Create(value);
        var valueParam = AddParameter($"value_{_parameterCounter}", guidValue);
        _parameterCounter++;

        var subqueryId = _subqueryCounter++;

        return $"""
            EXISTS (
                SELECT 1 FROM {_qualifiedSearchValues} sv{subqueryId}
                WHERE sv{subqueryId}.entity_type_id = {_alias}.entity_type_id
                  AND sv{subqueryId}.pool_id = {_alias}.pool_id
                  AND sv{subqueryId}.entity_id = {_alias}.entity_id
                  AND sv{subqueryId}.field_path = {fieldPathParam}
                  AND sv{subqueryId}.item_index >= 0
                  AND sv{subqueryId}.guid_value = {valueParam}
            )
            """;
    }

    public string Visit(LinkExistsExpression expression)
    {
        ValidateDirection(expression);

        if (_depth >= MaxLinkNestingDepth)
        {
            throw new InvalidOperationException(
                $"Link filter nesting exceeds the maximum depth of {MaxLinkNestingDepth}.");
        }

        var definition = expression.Definition;
        var linkTable = _tableNames.EntityLinks;

        var subqueryId = _subqueryCounter++;
        var linkAlias = $"lk{subqueryId}";
        var linkedAlias = $"le{subqueryId}";

        var linkTypeParam = AddParameter($"link_type_{_parameterCounter}", (int)definition.Link.Id);
        _parameterCounter++;

        string sourceTypeColumn, sourceIdColumn, targetTypeColumn, targetIdColumn;
        if (expression.Direction == LinkJoinDirection.LeftToRight)
        {
            sourceTypeColumn = "left_entity_type_id";
            sourceIdColumn = "left_entity_id";
            targetTypeColumn = "right_entity_type_id";
            targetIdColumn = "right_entity_id";
        }
        else
        {
            sourceTypeColumn = "right_entity_type_id";
            sourceIdColumn = "right_entity_id";
            targetTypeColumn = "left_entity_type_id";
            targetIdColumn = "left_entity_id";
        }

        var sb = new StringBuilder();
        _ = sb.Append(CultureInfo.InvariantCulture, $"""
            EXISTS (
                SELECT 1 FROM {linkTable} {linkAlias}
                JOIN {_tableNames.Entities} {linkedAlias}
                  ON {linkedAlias}.pool_id = {linkAlias}.pool_id
                  AND {linkedAlias}.entity_type_id = {linkAlias}.{targetTypeColumn}
                  AND {linkedAlias}.entity_id = {linkAlias}.{targetIdColumn}
                WHERE {linkAlias}.pool_id = {_alias}.pool_id
                  AND {linkAlias}.link_type_id = {linkTypeParam}
                  AND {linkAlias}.{sourceTypeColumn} = {_alias}.entity_type_id
                  AND {linkAlias}.{sourceIdColumn} = {_alias}.entity_id
            """);

        if (expression.LinkedFilter is not null)
        {
            var linkedEntityType = expression.Direction == LinkJoinDirection.LeftToRight ? definition.Right : definition.Left;
            var childBuilder = new SqlWhereClauseBuilder(
                _schemaName,
                _command,
                _dialect,
                linkedAlias,
                _tableNames,
                linkedEntityType,
                _depth + 1,
                _parameterCounter,
                _subqueryCounter);

            var linkedClause = childBuilder.BuildWhereClause(expression.LinkedFilter);
            _parameterCounter = childBuilder.ParameterCounter;
            _subqueryCounter = childBuilder.SubqueryCounter;

            _ = sb.Append(CultureInfo.InvariantCulture, $"""

                  AND ({linkedClause})
            """);
        }

        _ = sb.AppendLine();
        _ = sb.Append(')');

        return sb.ToString();
    }

    /// <summary>
    /// Validates that the link definition's source side (from the queried entity's point of view) matches the
    /// entity type being queried, when that type is known.
    /// </summary>
    private void ValidateDirection(LinkExistsExpression expression)
    {
        if (_queriedEntityType is null)
        {
            return;
        }

        var expectedSource = expression.Direction == LinkJoinDirection.LeftToRight
            ? expression.Definition.Left
            : expression.Definition.Right;

        if (expectedSource != _queriedEntityType.Value)
        {
            throw new InvalidOperationException(
                $"Link definition '{expression.Definition.Link.Name}' with direction {expression.Direction} expects the " +
                $"queried entity to be '{expectedSource.Name}', but the query is for '{_queriedEntityType.Value.Name}'.");
        }
    }

    /// <summary>
    /// Gets the appropriate column name and parameter value based on the value type.
    /// </summary>
    private static (string ColumnName, object ParameterValue) GetValueColumnAndParameter(object value) => value switch
    {
        Guid g => ("guid_value", g),
        string => ("string_value", value),
        decimal d => ("number_value", d),
        DateTimeOffset dto => ("datetime_value", dto.UtcDateTime),
        DateTime dt => ("datetime_value", dt.ToUniversalTime()),
        bool b => ("boolean_value", b),
        _ => throw new NotSupportedException($"Value type {value.GetType().Name} is not supported.")
    };

    /// <summary>
    /// Gets the column name for the given field type.
    /// </summary>
    private static string GetColumnNameForFieldType(FieldType fieldType) => fieldType switch
    {
        FieldType.String => "string_value",
        FieldType.Number => "number_value",
        FieldType.DateTime => "datetime_value",
        FieldType.Boolean => "boolean_value",
        FieldType.Guid => "guid_value",
        _ => throw new NotSupportedException($"Field type {fieldType} is not supported.")
    };

    /// <summary>
    /// Adds a parameter to the command and returns the parameter name.
    /// </summary>
    private string AddParameter(string name, object value)
    {
        var paramName = $"@{name}";
        _dialect.AddParameter(_command, paramName, value);
        return paramName;
    }

    /// <summary>
    /// Helper class for building SQL for array (bracket / <c>valFilter</c>) filters. Translates the filter
    /// recursively into a boolean SQL expression evaluated against a single correlated array item row ("it"),
    /// so AND/OR/NOT and arbitrary parenthesized grouping nest exactly as RFC 7644 §3.4.2.2 allows. Each leaf
    /// comparison becomes its own correlated <c>EXISTS</c> subquery against that same item (matched by
    /// <c>item_index</c>), so a condition that references a sub-field the item doesn't have simply evaluates
    /// to false for that leaf, the item itself is still a candidate.
    /// </summary>
    private sealed class ArrayItemSqlBuilder(
        string schemaName,
        DbCommand command,
        ISqlDialect dialect,
        string alias,
        string arrayFieldPath,
        int parameterCounter,
        int subqueryCounter)
    {
        private readonly string _qualifiedSearchValues = $"{dialect.QuoteIdentifier(schemaName)}.{dialect.QuoteIdentifier("search_values")}";
        private int _parameterCounter = parameterCounter;
        private int _subqueryCounter = subqueryCounter;

        public int ParameterCounter => _parameterCounter;
        public int SubqueryCounter => _subqueryCounter;

        /// <summary>
        /// Builds the outer <c>EXISTS</c> that requires the recursively-translated boolean expression to
        /// hold for one candidate array item. A filter with no <see cref="NotExpression"/> anywhere inside
        /// it can only be satisfied by an item that has a row for at least one of the sub-fields the filter
        /// references (every positive leaf requires a matching row to exist), so it drives the outer
        /// <c>EXISTS</c> directly off those referenced <c>field_path</c> values - a plain, indexed lookup.
        /// A filter containing a NOT can be satisfied by an item that has no row at all for the field(s) the
        /// NOT negates (e.g. <c>not (value pr)</c> must match an item with no "value" row), so it instead
        /// enumerates every row that belongs to this array, scoped by a prefix match against
        /// <c>field_path_text</c>.
        /// </summary>
        public string BuildArrayItemFilter(IQueryFilterExpression filter) =>
            ContainsNot(filter) ? BuildEnumeratedItemFilter(filter) : BuildIndexedItemFilter(filter);

        /// <summary>
        /// Returns whether the filter contains a <see cref="NotExpression"/> anywhere inside it, including
        /// nested under AND/OR.
        /// </summary>
        private static bool ContainsNot(IQueryFilterExpression filter) => filter switch
        {
            NotExpression => true,
            AndExpression and => and.Parts.Any(ContainsNot),
            OrExpression or => or.Parts.Any(ContainsNot),
            _ => false
        };

        /// <summary>
        /// Fast path for a NOT-free filter: drives the outer <c>EXISTS</c> directly off the <c>field_path</c>
        /// values the filter references (an exact, indexed lookup), instead of enumerating every row under
        /// this array. Every leaf in a NOT-free filter is a positive match, which can only be true for an
        /// item that has a row for that leaf's field, so any item satisfying the whole filter is guaranteed
        /// to have at least one row whose field_path is in this set - same-item semantics (AND/OR nesting
        /// of arbitrary depth) are then enforced by <see cref="TranslateItemExpression"/> exactly as before.
        /// </summary>
        private string BuildIndexedItemFilter(IQueryFilterExpression filter)
        {
            var subqueryId = _subqueryCounter++;
            var itemAlias = $"it{subqueryId}";

            var innerExpr = TranslateItemExpression(filter, itemAlias);

            var referencedFields = new List<Field>();
            CollectReferencedFields(filter, referencedFields);

            var seenPathIds = new HashSet<Guid>();
            var fieldParams = new List<string>();
            foreach (var field in referencedFields)
            {
                var fullPath = $"{arrayFieldPath}.{field.Path}";
                var pathId = StringNormalization.FieldPathId(fullPath, field.Casing);
                if (!seenPathIds.Add(pathId))
                {
                    continue;
                }

                fieldParams.Add(AddParameter($"array_outer_field_{_parameterCounter}_{fieldParams.Count}", dialect.FieldPathToParameterValue(pathId)));
            }

            _parameterCounter++;
            var inClause = string.Join(", ", fieldParams);

            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} {itemAlias}
                    WHERE {itemAlias}.entity_type_id = {alias}.entity_type_id
                      AND {itemAlias}.pool_id = {alias}.pool_id
                      AND {itemAlias}.entity_id = {alias}.entity_id
                      AND {itemAlias}.item_index >= 0
                      AND {itemAlias}.field_path IN ({inClause})
                      AND ({innerExpr})
                )
                """;
        }

        /// <summary>
        /// Recursively collects every field a filter's leaves reference, in traversal order (callers dedupe).
        /// </summary>
        private static void CollectReferencedFields(IQueryFilterExpression filter, List<Field> fields)
        {
            switch (filter)
            {
                case EqualExpression eq: fields.Add(eq.Field); break;
                case GreaterThanExpression gt: fields.Add(gt.Field); break;
                case LessThanExpression lt: fields.Add(lt.Field); break;
                case GreaterOrEqualExpression gte: fields.Add(gte.Field); break;
                case LessOrEqualExpression lte: fields.Add(lte.Field); break;
                case BetweenExpression between: fields.Add(between.Field); break;
                case InExpression inExpr: fields.Add(inExpr.Field); break;
                case ContainsExpression contains: fields.Add(contains.Field); break;
                case StartsWithExpression startsWith: fields.Add(startsWith.Field); break;
                case EndsWithExpression endsWith: fields.Add(endsWith.Field); break;
                case PresentExpression present: fields.Add(present.Field); break;
                case AndExpression and:
                    foreach (var part in and.Parts)
                    {
                        CollectReferencedFields(part, fields);
                    }

                    break;
                case OrExpression or:
                    foreach (var part in or.Parts)
                    {
                        CollectReferencedFields(part, fields);
                    }

                    break;
                default:
                    throw new FilterParseException($"Expression type {filter.GetType().Name} is not supported inside array (bracket) filters.");
            }
        }

        /// <summary>
        /// Enumeration path for a filter containing a NOT: scopes candidate items to rows that belong to
        /// this array (by field_path_text prefix), rather than to only the fields referenced by the filter,
        /// since an item that has a row for some other sub-field of this array, but none for the sub-field(s)
        /// the filter references, must still be a candidate item, e.g. `not (value pr)` must match an item
        /// that has no "value" row at all.
        /// </summary>
        private string BuildEnumeratedItemFilter(IQueryFilterExpression filter)
        {
            var subqueryId = _subqueryCounter++;
            var itemAlias = $"it{subqueryId}";

            var innerExpr = TranslateItemExpression(filter, itemAlias);

            // Request the predicate negated (NOT LIKE) and wrap it in NOT(): some dialects (PostgreSQL)
            // optimize a non-negated StartsWith with an extra sargable `col >= lo AND col < hi` range check
            // that assumes the column has a byte-ordered ("C") collation. string_value has that collation
            // explicitly, but field_path_text does not, it uses the database's default collation, under
            // which that range check can wrongly exclude matching rows. The negated form always takes the
            // plain (unoptimized) `NOT LIKE` path, so double-negating it here is correct for every dialect
            // and never hits the collation-sensitive optimization.
            //
            // OrdinalTextColumn wraps the column so the LIKE/NOT LIKE comparison itself is a byte-for-byte,
            // case- and accent-sensitive match regardless of the database's default collation (field_path_text
            // has no explicit binary collation, unlike string_value): without it, an accent- or
            // case-insensitive database collation could make this prefix match also accept a differently
            // cased or accented sibling array path.
            var prefixValue = $"{StringNormalization.UpperPath(arrayFieldPath)}.";
            var prefixParamIndex = 0;
            string AddPrefixParam(object v) => AddParameter($"array_prefix_{_parameterCounter}_{prefixParamIndex++}", v);
            var negatedPrefixPredicate = dialect.BuildPatternPredicate(dialect.OrdinalTextColumn($"{itemAlias}.field_path_text"), PatternMatchKind.StartsWith, prefixValue, negate: true, AddPrefixParam);
            var prefixPredicate = $"NOT ({negatedPrefixPredicate})";
            _parameterCounter++;

            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} {itemAlias}
                    WHERE {itemAlias}.entity_type_id = {alias}.entity_type_id
                      AND {itemAlias}.pool_id = {alias}.pool_id
                      AND {itemAlias}.entity_id = {alias}.entity_id
                      AND {itemAlias}.item_index >= 0
                      AND {prefixPredicate}
                      AND ({innerExpr})
                )
                """;
        }

        /// <summary>
        /// Recursively translates a filter expression into a boolean SQL expression evaluated against the
        /// single array item row <paramref name="itemAlias"/>. AND/OR/NOT map directly to their SQL
        /// counterparts; every leaf comparison becomes its own correlated <c>EXISTS</c> against
        /// <paramref name="itemAlias"/>'s <c>item_index</c>.
        /// </summary>
        private string TranslateItemExpression(IQueryFilterExpression filter, string itemAlias) => filter switch
        {
            EqualExpression eq => LeafComparison(eq.Field, "=", eq.Value, itemAlias),
            GreaterThanExpression gt => LeafComparison(gt.Field, ">", gt.Value, itemAlias),
            LessThanExpression lt => LeafComparison(lt.Field, "<", lt.Value, itemAlias),
            GreaterOrEqualExpression gte => LeafComparison(gte.Field, ">=", gte.Value, itemAlias),
            LessOrEqualExpression lte => LeafComparison(lte.Field, "<=", lte.Value, itemAlias),
            BetweenExpression between => LeafBetween(between, itemAlias),
            InExpression inExpr => LeafIn(inExpr, itemAlias),
            ContainsExpression contains => LeafPattern(contains.Field, PatternMatchKind.Contains, contains.Value, itemAlias),
            StartsWithExpression startsWith => LeafPattern(startsWith.Field, PatternMatchKind.StartsWith, startsWith.Value, itemAlias),
            EndsWithExpression endsWith => LeafPattern(endsWith.Field, PatternMatchKind.EndsWith, endsWith.Value, itemAlias),
            PresentExpression present => LeafPresent(present.Field, itemAlias),
            NotExpression not => $"NOT ({TranslateItemExpression(not.Inner, itemAlias)})",
            AndExpression and => string.Join(" AND ", and.Parts.Select(p => $"({TranslateItemExpression(p, itemAlias)})")),
            OrExpression or => string.Join(" OR ", or.Parts.Select(p => $"({TranslateItemExpression(p, itemAlias)})")),
            ArrayFilterExpression => throw new FilterParseException("Nested array filters (brackets within brackets) are not supported."),
            LinkExistsExpression => throw new FilterParseException("Link filters are not supported inside array (bracket) filters."),
            _ => throw new FilterParseException($"Expression type {filter.GetType().Name} is not supported inside array (bracket) filters.")
        };

        /// <summary>
        /// Builds the full (array-prefixed) field path parameter for a leaf expression's field.
        /// </summary>
        private string AddLeafFieldPathParam(Field field)
        {
            var fullPath = $"{arrayFieldPath}.{field.Path}";
            var param = AddParameter($"array_field_{_parameterCounter}", FieldPathToParam(dialect, fullPath, field.Casing));
            return param;
        }

        private string LeafComparison(Field field, string op, object value, string itemAlias)
        {
            var fieldPathParam = AddLeafFieldPathParam(field);
            var (columnName, paramValue) = GetValueColumnAndParameter(value);
            var valueParam = AddParameter($"array_value_{_parameterCounter}", paramValue);
            _parameterCounter++;

            var subqueryId = _subqueryCounter++;
            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} x{subqueryId}
                    WHERE x{subqueryId}.entity_type_id = {itemAlias}.entity_type_id
                      AND x{subqueryId}.pool_id = {itemAlias}.pool_id
                      AND x{subqueryId}.entity_id = {itemAlias}.entity_id
                      AND x{subqueryId}.item_index = {itemAlias}.item_index
                      AND x{subqueryId}.field_path = {fieldPathParam}
                      AND x{subqueryId}.{columnName} {op} {valueParam}
                )
                """;
        }

        private string LeafBetween(BetweenExpression between, string itemAlias)
        {
            var fieldPathParam = AddLeafFieldPathParam(between.Field);
            var (columnName, minParamValue) = GetValueColumnAndParameter(between.Min);
            var (_, maxParamValue) = GetValueColumnAndParameter(between.Max);
            var minParam = AddParameter($"array_min_{_parameterCounter}", minParamValue);
            var maxParam = AddParameter($"array_max_{_parameterCounter}", maxParamValue);
            _parameterCounter++;

            var subqueryId = _subqueryCounter++;
            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} x{subqueryId}
                    WHERE x{subqueryId}.entity_type_id = {itemAlias}.entity_type_id
                      AND x{subqueryId}.pool_id = {itemAlias}.pool_id
                      AND x{subqueryId}.entity_id = {itemAlias}.entity_id
                      AND x{subqueryId}.item_index = {itemAlias}.item_index
                      AND x{subqueryId}.field_path = {fieldPathParam}
                      AND x{subqueryId}.{columnName} BETWEEN {minParam} AND {maxParam}
                )
                """;
        }

        private string LeafIn(InExpression inExpr, string itemAlias)
        {
            var valuesList = new List<object>();
            foreach (var value in inExpr.Values)
            {
                valuesList.Add(value);
            }

            if (valuesList.Count == 0)
            {
                // IN with empty list never matches.
                return dialect.FalseLiteral;
            }

            var fieldPathParam = AddLeafFieldPathParam(inExpr.Field);
            var (columnName, _) = GetValueColumnAndParameter(valuesList[0]);

            var valueParams = new List<string>();
            for (var i = 0; i < valuesList.Count; i++)
            {
                var (_, val) = GetValueColumnAndParameter(valuesList[i]);
                valueParams.Add(AddParameter($"array_in_{_parameterCounter}_{i}", val));
            }

            _parameterCounter++;
            var inClause = string.Join(", ", valueParams);

            var subqueryId = _subqueryCounter++;
            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} x{subqueryId}
                    WHERE x{subqueryId}.entity_type_id = {itemAlias}.entity_type_id
                      AND x{subqueryId}.pool_id = {itemAlias}.pool_id
                      AND x{subqueryId}.entity_id = {itemAlias}.entity_id
                      AND x{subqueryId}.item_index = {itemAlias}.item_index
                      AND x{subqueryId}.field_path = {fieldPathParam}
                      AND x{subqueryId}.{columnName} IN ({inClause})
                )
                """;
        }

        private string LeafPattern(Field field, PatternMatchKind kind, string value, string itemAlias)
        {
            var fieldPathParam = AddLeafFieldPathParam(field);
            var subqueryId = _subqueryCounter++;

            var paramIndex = 0;
            string AddPatternParam(object v) => AddParameter($"array_value_{_parameterCounter}_{paramIndex++}", v);
            var predicate = dialect.BuildPatternPredicate($"x{subqueryId}.string_value", kind, value, negate: false, AddPatternParam);
            _parameterCounter++;

            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} x{subqueryId}
                    WHERE x{subqueryId}.entity_type_id = {itemAlias}.entity_type_id
                      AND x{subqueryId}.pool_id = {itemAlias}.pool_id
                      AND x{subqueryId}.entity_id = {itemAlias}.entity_id
                      AND x{subqueryId}.item_index = {itemAlias}.item_index
                      AND x{subqueryId}.field_path = {fieldPathParam}
                      AND {predicate}
                )
                """;
        }

        private string LeafPresent(Field field, string itemAlias)
        {
            var fieldPathParam = AddLeafFieldPathParam(field);
            _parameterCounter++;
            var columnName = GetColumnNameForFieldType(field.Type);

            var subqueryId = _subqueryCounter++;
            return $"""
                EXISTS (
                    SELECT 1 FROM {_qualifiedSearchValues} x{subqueryId}
                    WHERE x{subqueryId}.entity_type_id = {itemAlias}.entity_type_id
                      AND x{subqueryId}.pool_id = {itemAlias}.pool_id
                      AND x{subqueryId}.entity_id = {itemAlias}.entity_id
                      AND x{subqueryId}.item_index = {itemAlias}.item_index
                      AND x{subqueryId}.field_path = {fieldPathParam}
                      AND x{subqueryId}.{columnName} IS NOT NULL
                )
                """;
        }

        private static string GetColumnNameForFieldType(FieldType fieldType) => fieldType switch
        {
            FieldType.String => "string_value",
            FieldType.Number => "number_value",
            FieldType.DateTime => "datetime_value",
            FieldType.Boolean => "boolean_value",
            FieldType.Guid => "guid_value",
            _ => throw new NotSupportedException($"Field type {fieldType} is not supported.")
        };

        private static (string ColumnName, object ParameterValue) GetValueColumnAndParameter(object value) => value switch
        {
            Guid g => ("guid_value", g),
            string => ("string_value", value),
            decimal d => ("number_value", d),
            DateTimeOffset dto => ("datetime_value", dto),
            DateTime dt => ("datetime_value", new DateTimeOffset(dt.ToUniversalTime())),
            bool b => ("boolean_value", b),
            _ => throw new NotSupportedException($"Value type {value.GetType().Name} is not supported.")
        };

        private string AddParameter(string name, object value)
        {
            var paramName = $"@{name}";
            dialect.AddParameter(command, paramName, value);
            return paramName;
        }
    }
}
