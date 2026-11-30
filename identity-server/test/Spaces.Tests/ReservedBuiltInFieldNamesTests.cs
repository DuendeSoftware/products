// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Stores.Storage;
using Duende.Spaces.Internal.Storage;

namespace Duende.Spaces;

/// <summary>
/// Tests for the reserved built-in field names (<see cref="ReservedBuiltInFieldNames"/>) that a space's
/// schema attribute code can't use because it would collide with a built-in search field.
/// </summary>
public sealed class ReservedBuiltInFieldNamesTests
{
    // The reserved list covers everything SpaceRepository.BuildSearchFields writes. Uses a fully populated
    // sample (match patterns with both an origin and a path, so both OriginField and OriginWithPathField get
    // written) and an empty schema, so only built-in paths appear.
    [Fact]
    public void space_reserved_names_cover_built_in_fields()
    {
        var patterns = new[]
        {
            new SpaceMatchPattern { Origin = "https://example.com", Path = "/tenant-a" },
            new SpaceMatchPattern { Origin = "https://other.example.com" },
        };

        var fields = SpaceRepository.BuildSearchFields(
            name: "space1",
            enabled: true,
            poolId: 1,
            isDeleted: false,
            patterns: patterns,
            schema: null,
            attributes: null);

        var topLevelPaths = fields
            .Select(f => f.FieldPath.Split('.')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        topLevelPaths.ShouldNotBeEmpty();

        var reserved = ReservedBuiltInFieldNames.ForSchema(SchemaId.Space);
        reserved.ShouldNotBeNull();

        foreach (var path in topLevelPaths)
        {
            reserved!.Contains(path).ShouldBeTrue($"'{path}' is written by SpaceRepository.BuildSearchFields but isn't in ReservedBuiltInFieldNames.");
        }
    }

    // A write with a space extended attribute code colliding with a built-in field is rejected, whichever
    // casing is used; see ExtendedAttributeStorage.ValidateIndexable, the check every space write runs.
    [Fact]
    public void space_write_with_colliding_code_is_rejected()
    {
        var schema = new TestSchema(new Dictionary<AttributeCode, AttributeDefinition>
        {
            [AttributeCode.Create("enabled")] = new()
            {
                Code = AttributeCode.Create("enabled"),
                AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
                IsQueryable = true
            }
        });
        var attributes = new[] { AttributeValue.Load(AttributeCode.Create("enabled"), true) };

        var error = ExtendedAttributeStorage.ValidateIndexable(SchemaId.Space, schema, attributes);

        error.ShouldNotBeNull();
        error.Message.ShouldContain("enabled");
    }

    private sealed class TestSchema(IReadOnlyDictionary<AttributeCode, AttributeDefinition> definitions) : IReadOnlyAttributeSchema
    {
        public IReadOnlyDictionary<AttributeCode, AttributeDefinition> AttributeDefinitions => definitions;
        public IReadOnlyDictionary<AttributeGroupCode, AttributeGroup> Groups { get; } = new Dictionary<AttributeGroupCode, AttributeGroup>();
    }
}
