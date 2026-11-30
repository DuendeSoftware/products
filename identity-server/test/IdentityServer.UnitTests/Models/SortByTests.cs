// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Models = Duende.IdentityServer.Models;

namespace IdentityServer.UnitTests.ModelsTests;

/// <summary>
/// Tests the <see cref="Models.SortBy"/> factories and the implicit conversions to
/// <see cref="Models.SortBy{TField}"/>, plus that <see cref="Models.QueryRequest"/>'s typed <c>Create</c>
/// overloads still infer <c>TSort</c> from a <see cref="Models.SortBy.Field{TField}"/> argument.
/// </summary>
public class SortByTests
{
    private enum TestSortField
    {
        Name,
        CreatedAt
    }

    [Fact]
    public void Ascending_creates_a_sort_by_field_in_ascending_direction()
    {
        var sort = Models.SortBy.Ascending(TestSortField.Name);

        sort.Field.ShouldBe(TestSortField.Name);
        sort.Direction.ShouldBe(Models.SortDirection.Ascending);
    }

    [Fact]
    public void Descending_creates_a_sort_by_field_in_descending_direction()
    {
        var sort = Models.SortBy.Descending(TestSortField.CreatedAt);

        sort.Field.ShouldBe(TestSortField.CreatedAt);
        sort.Direction.ShouldBe(Models.SortDirection.Descending);
    }

    [Fact]
    public void Attribute_accepts_an_AttributeDefinition()
    {
        var definition = new AttributeDefinition { Code = AttributeCode.Create("region"), AttributeType = new ScalarAttributeType(ScalarDataType.String) };

        var sort = Models.SortBy.Attribute(definition, Models.SortDirection.Descending);

        sort.Code.Value.ShouldBe("region");
        sort.Direction.ShouldBe(Models.SortDirection.Descending);
    }

    [Fact]
    public void Attribute_accepts_a_TypedAttributeDefinition_through_its_implicit_conversion()
    {
        var typed = new TypedAttributeDefinition<string>(AttributeCode.Create("region"), new ScalarAttributeType(ScalarDataType.String));

        var sort = Models.SortBy.Attribute(typed);

        sort.Code.Value.ShouldBe("region");
        sort.Direction.ShouldBe(Models.SortDirection.Ascending);
    }

    [Fact]
    public void SortByTField_converts_implicitly_from_a_typed_field_value()
    {
        Models.SortBy<TestSortField> sort = TestSortField.Name;

        sort.Field.ShouldBe(TestSortField.Name);
        sort.Attribute.ShouldBeNull();
    }

    [Fact]
    public void SortByTField_converts_implicitly_from_SortBy_Field()
    {
        Models.SortBy<TestSortField> sort = Models.SortBy.Field(TestSortField.CreatedAt, Models.SortDirection.Descending);

        sort.Field.ShouldBe(TestSortField.CreatedAt);
        sort.Direction.ShouldBe(Models.SortDirection.Descending);
    }

    [Fact]
    public void SortByTField_converts_implicitly_from_SortBy_Attribute()
    {
        Models.SortBy<TestSortField> sort = Models.SortBy.Attribute(AttributeCode.Create("region"));

        sort.Field.ShouldBeNull();
        sort.Attribute!.Value.ShouldBe("region");
    }

    [Fact]
    public void QueryRequest_Create_infers_TSort_from_SortBy_Field_without_explicit_type_arguments()
    {
        var request = Models.QueryRequest.Create("the-filter", Models.SortBy.Field(TestSortField.Name));

        request.Filter!.FilterValue.ShouldBe("the-filter");
        request.Sort!.Field.ShouldBe(TestSortField.Name);
    }
}
