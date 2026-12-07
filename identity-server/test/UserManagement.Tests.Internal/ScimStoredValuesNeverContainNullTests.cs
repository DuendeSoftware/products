// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.UserManagement;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Duende.UserManagement.Scim.Internal;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.Extensions.DependencyInjection;
using ProfileSubjectKey = Duende.UserManagement.Profiles.Internal.Storage.UserSubjectIdDskV1;

namespace Duende.Platform.UserManagement;

/// <summary>
/// Plan Task 3, step 8: a null sub-attribute or list element coming through SCIM is left out rather
/// than stored. These tests write through <see cref="ScimUserCommandProcessor"/> directly (no HTTP),
/// then read the raw stored DSO and assert no attribute value contains a JSON null at any depth.
/// </summary>
public sealed class ScimStoredValuesNeverContainNullTests : IAsyncLifetime
{
    private static readonly AttributeCode NameCode = AttributeCode.Create("name");
    private static readonly AttributeCode EmailsCode = AttributeCode.Create("emails");

    private static readonly ComplexAttributeType NameType = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AttributeCode.Create("givenName")] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [AttributeCode.Create("familyName")] = ComplexAttributeProperty.Of(ScalarDataType.String)
    });

    private static readonly ComplexAttributeType EmailType = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
        [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String)
    });

    private static readonly AttributeCode AddressCode = AttributeCode.Create("address");

    private static readonly ComplexAttributeType CoordinatesType = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AttributeCode.Create("lat")] = ComplexAttributeProperty.Of(ScalarDataType.String)
    });

    private static readonly ComplexAttributeType AddressType = new(new Dictionary<AttributeCode, ComplexAttributeProperty>
    {
        [AttributeCode.Create("coordinates")] = ComplexAttributeProperty.Of(CoordinatesType)
    });

    private readonly SchemaConfiguration _schemaConfig = new()
    {
        SchemaId = SchemaId.UserProfile,
        AttributeDefinitions =
        [
            new AttributeDefinition { Code = AttributeCode.Create("username"), AttributeType = new ScalarAttributeType(ScalarDataType.String), IsUnique = true, IsQueryable = true },
            new AttributeDefinition { Code = NameCode, AttributeType = NameType },
            new AttributeDefinition { Code = EmailsCode, AttributeType = new ListAttributeType(EmailType) },
            new AttributeDefinition { Code = AddressCode, AttributeType = AddressType }
        ]
    };

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider _services = null!;
    private IPartitionedStorageFactory _partitionedStorageFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _services = await UsersServiceProviderFactory.CreateUsersBuilderAsync(null, false, services =>
        {
            _ = services.AddSingleton<ISchemaStore>(new InMemorySchemaStore([_schemaConfig]));
            _ = services.AddSingleton<IServerUrls>(new TestServerUrls());
            _ = services.AddScoped<ScimUserCommandProcessor>();
        });
        _partitionedStorageFactory = _services.GetRequiredService<IPartitionedStorageFactory>();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task scim_create_with_a_null_sub_attribute_and_a_null_list_element_stores_no_json_null()
    {
        var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            UserName = "stored-null-check",
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                [NameCode.Value] = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                {
                    ["givenName"] = "Null",
                    ["familyName"] = null
                }),
                [EmailsCode.Value] = JsonSerializer.SerializeToElement(new object?[]
                {
                    new Dictionary<string, object?> { ["value"] = "null-check@example.com", ["type"] = null },
                    null
                })
            }
        };

        var result = await processor.CreateAsync(request, _ct);

        result.StatusCode.ShouldBe(201, result.Detail);
        var subjectId = UserSubjectId.Create(result.ResourceId.ShouldNotBeNull());
        await AssertNoStoredJsonNullAsync(subjectId);
    }

    [Fact]
    public async Task scim_patch_replace_with_a_null_sub_attribute_stores_no_json_null()
    {
        var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
        var created = await processor.CreateAsync(new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            UserName = "patch-null-check",
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                [NameCode.Value] = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                {
                    ["givenName"] = "Before",
                    ["familyName"] = "Original"
                })
            }
        }, _ct);
        created.StatusCode.ShouldBe(201, created.Detail);
        var subjectId = UserSubjectId.Create(created.ResourceId.ShouldNotBeNull());

        var patched = await processor.PatchAsync(created.ResourceId!, new ScimPatchRequest
        {
            Schemas = [ScimConstants.PatchOpSchemaUrn],
            Operations =
            [
                new ScimPatchOperation
                {
                    Op = "replace",
                    Path = "name",
                    Value = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                    {
                        ["givenName"] = "After",
                        ["familyName"] = null
                    })
                }
            ]
        }, null, _ct);

        patched.StatusCode.ShouldBe(200, patched.Detail);
        await AssertNoStoredJsonNullAsync(subjectId);
    }

    [Fact]
    public async Task scim_patch_replace_of_a_two_level_nested_path_with_null_removes_the_deeper_key_and_the_attribute_once_empty()
    {
        var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
        var created = await processor.CreateAsync(new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            UserName = "nested-dot-notation-null",
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                [AddressCode.Value] = JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                {
                    ["coordinates"] = new Dictionary<string, object?> { ["lat"] = "51.0" }
                })
            }
        }, _ct);
        created.StatusCode.ShouldBe(201, created.Detail);
        var subjectId = UserSubjectId.Create(created.ResourceId.ShouldNotBeNull());

        var patched = await processor.PatchAsync(created.ResourceId!, new ScimPatchRequest
        {
            Schemas = [ScimConstants.PatchOpSchemaUrn],
            Operations =
            [
                new ScimPatchOperation
                {
                    Op = "replace",
                    Path = "address.coordinates.lat",
                    Value = JsonSerializer.SerializeToElement((string?)null)
                }
            ]
        }, null, _ct);

        patched.StatusCode.ShouldBe(200, patched.Detail);
        await AssertNoStoredJsonNullAsync(subjectId);

        var storage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var result = await storage.TryReadAsync(
            UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        result.Found.ShouldBeTrue();
        var dso = UserProfileDso.ToCurrent(result.Dso);

        // The deeper key ("lat") was the only property under "coordinates", and "coordinates" was the
        // only property under "address": removing it empties both nested dictionaries, so the whole
        // "address" attribute is left out, not stored as an empty dictionary.
        dso.Attributes.ShouldNotContain(a => a.Name == AddressCode.Value);
    }

    private async Task AssertNoStoredJsonNullAsync(UserSubjectId subjectId)
    {
        var storage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var result = await storage.TryReadAsync(
            UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        result.Found.ShouldBeTrue();

        var dso = UserProfileDso.ToCurrent(result.Dso);
        foreach (var attribute in dso.Attributes)
        {
            AssertNoJsonNull(JsonSerializer.SerializeToElement(attribute.Value));
        }
    }

    private static void AssertNoJsonNull(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                throw new InvalidOperationException("A stored attribute value contained a JSON null.");
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    AssertNoJsonNull(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    AssertNoJsonNull(item);
                }
                break;
        }
    }

    private sealed class TestServerUrls : IServerUrls
    {
        public string Origin { get; set; } = "https://example.com";
        public string? BasePath { get; set; }
    }
}
