// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Sqlite.Internal;
using Microsoft.Data.Sqlite;

namespace Duende.Storage.Internal.Querying;

public sealed class SqlWhereClauseBuilderTests : VerifyBase
{
    public SqlWhereClauseBuilderTests() : base()
    {
    }

    private static readonly ISqlDialect Dialect = new SqliteDialect();
    private const string Schema = "main";

    private static (SqlWhereClauseBuilder Builder, SqliteCommand Command) CreateBuilder()
    {
        var command = new SqliteCommand();
        var builder = new SqlWhereClauseBuilder(Schema, command, Dialect);
        return (builder, command);
    }

    private static string FormatValue(object? value) => value switch
    {
        byte[] bytes when bytes.Length == 16 => new Guid(bytes).ToString(),
        _ => value?.ToString() ?? "NULL"
    };

    private static string BuildAndDescribeParameters(SqlWhereClauseBuilder builder, SqliteCommand command, IQueryExpression expression)
    {
        var sql = builder.BuildWhereClause(expression);
        var parameters = command.Parameters
            .Cast<SqliteParameter>()
            .Select(p => $"{p.ParameterName} = {FormatValue(p.Value)}")
            .ToList();
        return $"SQL:\n{sql}\n\nParameters:\n{string.Join("\n", parameters)}";
    }

    [Fact]
    public async Task all_expression()
    {
        var (builder, command) = CreateBuilder();
        var result = BuildAndDescribeParameters(builder, command, AllExpression.Instance);
        _ = await Verify(result);
    }

    [Fact]
    public async Task equal_expression_string_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("userName");
        var expression = field.Equals("alice");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task equal_expression_number_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("age");
        var expression = field.Equals(42m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task equal_expression_system_field_created()
    {
        var (builder, command) = CreateBuilder();
        var field = new DateTimeField(SystemFields.Created);
        var expression = new EqualExpression(field, new DateTime(2024, 1, 15, 0, 0, 0, DateTimeKind.Utc));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task contains_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("displayName");
        var expression = field.Contains("alice");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task contains_expression_with_wildcards()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("displayName");
        var expression = field.Contains("al%ice_test");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task starts_with_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("userName");
        var expression = field.StartsWith("ali");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task ends_with_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("email");
        var expression = field.EndsWith("@example.com");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task greater_than_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("age");
        var expression = field.GreaterThan(18m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task greater_than_expression_system_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new DateTimeField(SystemFields.LastUpdated);
        var expression = new GreaterThanExpression(field, new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task less_than_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("score");
        var expression = field.LessThan(100m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task greater_or_equal_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("age");
        var expression = field.GreaterOrEqual(18m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task less_or_equal_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("age");
        var expression = field.LessOrEqual(65m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task between_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("age");
        var expression = field.Between(18m, 65m);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task between_expression_system_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new DateTimeField(SystemFields.Created);
        var expression = new BetweenExpression(field,
            new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2024, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task in_expression_string_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("status");
        var expression = field.In(["active", "pending"]);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task in_expression_number_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("priority");
        var expression = field.In([1m, 2m, 3m]);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task in_expression_empty_list()
    {
        var (builder, command) = CreateBuilder();
        var field = new NumberField("priority");
        var expression = field.In([]);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task in_expression_system_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new DateTimeField(SystemFields.Created);
        var expression = new InExpression(field, new[]
        {
            new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task present_expression_scalar_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("email");
        var expression = new PresentExpression(field);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task present_expression_array_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringArrayField("emails");
        var expression = new PresentExpression(field);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task present_expression_system_field()
    {
        var (builder, command) = CreateBuilder();
        var field = new DateTimeField(SystemFields.Created);
        var expression = new PresentExpression(field);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_contains_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringArrayField("emails");
        var expression = field.Contains("alice@example.com");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_contains_expression_literal_insensitive_upcases_the_value()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringArrayField("emails");
        var expression = new ArrayContainsExpression(field, StringNormalization.Value("Alice", field.Casing));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_contains_expression_literal_sensitive_keeps_raw_casing()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringArrayField("emails", casing: StringCasing.Sensitive);
        var expression = new ArrayContainsExpression(field, StringNormalization.Value("Alice", field.Casing));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task equal_expression_sensitive_string_field_produces_a_different_field_path_and_value_than_insensitive()
    {
        var (insensitiveBuilder, insensitiveCommand) = CreateBuilder();
        var insensitiveField = new StringField("userName");
        var insensitiveExpression = insensitiveField.Equals("Alice");
        var insensitiveResult = BuildAndDescribeParameters(insensitiveBuilder, insensitiveCommand, insensitiveExpression);

        var (sensitiveBuilder, sensitiveCommand) = CreateBuilder();
        var sensitiveField = new StringField("userName", casing: StringCasing.Sensitive);
        var sensitiveExpression = sensitiveField.Equals("Alice");
        var sensitiveResult = BuildAndDescribeParameters(sensitiveBuilder, sensitiveCommand, sensitiveExpression);

        insensitiveResult.ShouldNotBe(sensitiveResult);
        _ = await Verify(sensitiveResult);
    }

    [Fact]
    public async Task contains_expression_sensitive_string_field_keeps_raw_casing_in_the_like_pattern()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("displayName", casing: StringCasing.Sensitive);
        var expression = field.Contains("Alice");
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task not_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("status");
        var inner = field.Equals("inactive");
        var expression = new NotExpression(inner);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task and_expression()
    {
        var (builder, command) = CreateBuilder();
        var nameField = new StringField("userName");
        var ageField = new NumberField("age");
        var expression = new AndExpression([nameField.Equals("alice"), ageField.GreaterThan(18m)]);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task or_expression()
    {
        var (builder, command) = CreateBuilder();
        var field = new StringField("status");
        var expression = new OrExpression([field.Equals("active"), field.Equals("pending")]);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_filter_expression_single_condition()
    {
        var (builder, command) = CreateBuilder();
        var typeField = new StringField("type");
        var expression = new ArrayFilterExpression("emails", typeField.Equals("work"));
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_filter_expression_and_conditions()
    {
        var (builder, command) = CreateBuilder();
        var typeField = new StringField("type");
        var valueField = new StringField("value");
        var filter = new AndExpression([typeField.Equals("work"), valueField.Contains("@example.com")]);
        var expression = new ArrayFilterExpression("emails", filter);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_filter_expression_or_conditions()
    {
        var (builder, command) = CreateBuilder();
        var typeField = new StringField("type");
        var filter = new OrExpression([typeField.Equals("work"), typeField.Equals("home")]);
        var expression = new ArrayFilterExpression("emails", filter);
        var result = BuildAndDescribeParameters(builder, command, expression);
        _ = await Verify(result);
    }

    [Fact]
    public async Task array_filter_expression_with_not_enumerates_items_instead_of_driving_off_field_path()
    {
        var (builder, command) = CreateBuilder();
        var typeField = new StringField("type");
        var filter = new NotExpression(typeField.Equals("personal"));
        var expression = new ArrayFilterExpression("emails", filter);
        var result = BuildAndDescribeParameters(builder, command, expression);

        // The NOT path can't drive off field_path (an item with no "type" row at all must still be a
        // candidate), so it keeps the field_path_text prefix enumeration, not the fast "field_path IN (...)" lookup.
        result.ShouldContain("field_path_text");
        result.ShouldNotContain("field_path IN");

        _ = await Verify(result);
    }

    [Fact]
    public void array_filter_expression_without_not_drives_off_referenced_field_paths()
    {
        var (builder, command) = CreateBuilder();
        var typeField = new StringField("type");
        var valueField = new StringField("value");
        var filter = new AndExpression([typeField.Equals("work"), valueField.Contains("@example.com")]);
        var expression = new ArrayFilterExpression("emails", filter);
        var result = BuildAndDescribeParameters(builder, command, expression);

        // The fast path drives the outer EXISTS off the referenced field_path values directly, an
        // indexed lookup, instead of enumerating every row under the array by field_path_text.
        result.ShouldContain("field_path IN");
        result.ShouldNotContain("field_path_text");
    }

    // --- ArrayFilterExpression field-path id: the combined "array.inner" path must carry the inner
    // field's own casing (StringNormalization.FieldPathId("EMAILS.VALUE", casing)), not just the
    // uppercased combined path — a Sensitive inner field must get a different id than the Insensitive one.

    private static Guid SingleArrayFieldPathParam(SqliteCommand command)
    {
        var names = command.Parameters.Cast<SqliteParameter>().Select(p => p.ParameterName).ToList();
        var matches = command.Parameters
            .Cast<SqliteParameter>()
            .Where(p => p.ParameterName.Contains("array_field_", StringComparison.Ordinal))
            .ToList();
        if (matches.Count != 1)
        {
            throw new InvalidOperationException($"Expected 1 array_field_ param, found {matches.Count}. All params: {string.Join(",", names)}");
        }
        return new Guid((byte[])matches[0].Value!);
    }

    [Fact]
    public void array_filter_expression_sensitive_inner_field_uses_the_sensitive_combined_path_id()
    {
        var (builder, command) = CreateBuilder();
        var valueField = new StringField("value", casing: StringCasing.Sensitive);
        var expression = new ArrayFilterExpression("emails", valueField.Equals("Work"));

        _ = builder.BuildWhereClause(expression);

        var actual = SingleArrayFieldPathParam(command);

        // Hard-coded literal: StringNormalization.FieldPathId("EMAILS.VALUE", StringCasing.Sensitive).
        actual.ShouldBe(Guid.Parse("19da7d96-31ce-0374-a5a2-8c52a6e2da07"));
        actual.ShouldBe(StringNormalization.FieldPathId("EMAILS.VALUE", StringCasing.Sensitive));
    }

    [Fact]
    public void array_filter_expression_insensitive_inner_field_uses_the_old_combined_path_id()
    {
        var (builder, command) = CreateBuilder();
        var valueField = new StringField("value", casing: StringCasing.Insensitive);
        var expression = new ArrayFilterExpression("emails", valueField.Equals("Work"));

        _ = builder.BuildWhereClause(expression);

        var actual = SingleArrayFieldPathParam(command);

        // Hard-coded literal: StringNormalization.FieldPathId("EMAILS.VALUE", StringCasing.Insensitive).
        actual.ShouldBe(Guid.Parse("45aa6524-c732-d63a-ada3-56ad96a7fab6"));
        actual.ShouldBe(StringNormalization.FieldPathId("EMAILS.VALUE", StringCasing.Insensitive));

        // And it must differ from the Sensitive-field id above.
        actual.ShouldNotBe(StringNormalization.FieldPathId("EMAILS.VALUE", StringCasing.Sensitive));
    }
}
