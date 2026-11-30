// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Internal;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Expressions;
using Duende.Storage.Internal.Querying.Fields;
using Models = Duende.IdentityServer.Models;

namespace IdentityServer.UnitTests.Internal;

/// <summary>
/// Tests the system field plumbing in <see cref="AdminQueryModel{TSort}"/>: without a
/// <c>builtInResolver</c>, every entity's built-in fields automatically include
/// <c>created_at</c>/<c>last_updated_at</c>, mapped to <see cref="SystemFields.CreatedAtField"/> and
/// <see cref="SystemFields.LastUpdatedAtField"/>.
/// </summary>
public class AdminQueryModelTests
{
    public enum TestSort
    {
        Name
    }

    private static AdminQueryModel<TestSort> CreateModel(IReadOnlyDictionary<string, Field>? builtInFields = null) =>
        new(
            "test",
            builtInFields ?? new Dictionary<string, Field> { ["name"] = new StringField("NAME") },
            _ => new StringField("NAME"));

    [Fact]
    public void Created_at_expression_translates_to_the_system_date_time_field()
    {
        var model = CreateModel();

        var result = model.TranslateExpression(
            Models.SearchExpression.Create("created_at gt \"2026-01-01T00:00:00Z\""),
            schema: null);

        var comparison = result.ShouldBeOfType<GreaterThanExpression>();
        comparison.Field.Path.ShouldBe(SystemFields.CreatedAtField.Path);
        comparison.Field.ShouldBeOfType<DateTimeField>();
    }

    [Fact]
    public void Last_updated_at_expression_is_resolved_case_insensitively_to_the_system_date_time_field()
    {
        var model = CreateModel();

        var result = model.TranslateExpression(
            Models.SearchExpression.Create("LAST_UPDATED_AT lt \"2026-01-01T00:00:00Z\""),
            schema: null);

        var comparison = result.ShouldBeOfType<LessThanExpression>();
        comparison.Field.Path.ShouldBe(SystemFields.LastUpdatedAtField.Path);
        comparison.Field.ShouldBeOfType<DateTimeField>();
    }

    [Fact]
    public void Unknown_field_error_lists_both_system_field_names()
    {
        var model = CreateModel();

        var ex = Should.Throw<Models.InvalidQueryException>(() =>
            model.TranslateExpression(Models.SearchExpression.Create("bogus eq \"x\""), schema: null));

        ex.Message.ShouldContain(SystemFields.CreatedAttributeName);
        ex.Message.ShouldContain(SystemFields.LastUpdatedAttributeName);
    }

    [Fact]
    public void Constructor_throws_when_a_caller_supplies_created_at_as_a_built_in_field()
    {
        var builtInFields = new Dictionary<string, Field>
        {
            ["name"] = new StringField("NAME"),
            [SystemFields.CreatedAttributeName] = new StringField("SOMETHING_ELSE")
        };

        Should.Throw<ArgumentException>(() => CreateModel(builtInFields));
    }

    [Fact]
    public void Constructor_throws_when_a_caller_supplies_last_updated_at_as_a_built_in_field()
    {
        var builtInFields = new Dictionary<string, Field>
        {
            ["name"] = new StringField("NAME"),
            [SystemFields.LastUpdatedAttributeName] = new StringField("SOMETHING_ELSE")
        };

        Should.Throw<ArgumentException>(() => CreateModel(builtInFields));
    }
}
