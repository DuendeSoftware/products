// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Scim.Internal;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimRequestMapperTests : IAsyncLifetime
{
    private ServiceProvider _serviceProvider = null!;
    private ISchemaAdmin _schemaAdmin = null!;
    private ISchemaStore _schemaStore = null!;
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();
        _schemaStore = _serviceProvider.GetRequiredService<ISchemaStore>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    private async Task AddDefinitionAsync(AttributeDefinition definition)
    {
        var getResult = await _schemaAdmin.GetAsync(SchemaId.UserProfile, _ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(definition);
        var saveResult = getResult.Found
            ? await _schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, _ct)
            : await _schemaAdmin.CreateAsync(schema, _ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    private Task<IReadOnlyAttributeSchema> GetSchemaAsync() => _schemaStore.GetAsync(SchemaId.UserProfile, _ct);

    [Fact]
    public async Task StringAttributeMapsToAttributeValueWithStringValue()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("nickname"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("Nickname")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["nickname"] = JsonDocument.Parse("\"Nicky\"").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(AttributeCode.Create("nickname"), out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        attr!.UntypedValue.ShouldBe("Nicky");
    }

    [Fact]
    public async Task BooleanAttributeMapsToAttributeValueWithBoolValue()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("enabled"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
            Description = AttributeDescription.Create("Enabled flag")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["enabled"] = JsonDocument.Parse("true").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(AttributeCode.Create("enabled"), out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        attr!.UntypedValue.ShouldBe(true);
    }

    [Theory]
    [InlineData("\"true\"", true)]
    [InlineData("\"false\"", false)]
    [InlineData("\"TRUE\"", true)]
    [InlineData("\"False\"", false)]
    [InlineData("\" true \"", true)]
    [InlineData("\"\\tfalse\\n\"", false)]
    public async Task BooleanAttributeAcceptsStringEncodedValue(string json, bool expected)
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("enabled"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
            Description = AttributeDescription.Create("Enabled flag")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["enabled"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(AttributeCode.Create("enabled"), out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        attr!.UntypedValue.ShouldBe(expected);
    }

    [Fact]
    public async Task BooleanAttributeRejectsNonBooleanStringValue()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("enabled"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
            Description = AttributeDescription.Create("Enabled flag")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["enabled"] = JsonDocument.Parse("\"yes\"").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse();
        _ = result.ErrorDetail.ShouldNotBeNull();
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }

    [Theory]
    [InlineData("\"true\"", true)]
    [InlineData("\"false\"", false)]
    public async Task ListOfComplexBooleanSubAttributeAcceptsStringEncodedValue(string primaryJson, bool expected)
    {
        var emailsCode = AttributeCode.Create("emails");
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = emailsCode,
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("Emails")
        });
        var schema = await GetSchemaAsync();

        var json = $$"""[{"value":"alice@example.com","primary":{{primaryJson}}}]""";
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["emails"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(emailsCode, out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        var list = attr!.UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        var email = list!.ShouldHaveSingleItem().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        email!["primary"].ShouldBe(expected);
    }

    [Fact]
    public async Task Map_with_two_primary_emails_returns_invalid_value_error()
    {
        var emailsCode = AttributeCode.Create("emails");
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = emailsCode,
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("Emails")
        });
        var schema = await GetSchemaAsync();

        const string json = """
            [
                {"value":"alice@example.com","primary":true},
                {"value":"bob@example.com"},
                {"value":"carol@example.com","primary":true}
            ]
            """;
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["emails"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorDetail.ShouldBe("The attribute 'emails' has more than one entry marked primary, and only one entry can be primary.");
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }

    [Fact]
    public async Task Map_with_two_primary_emails_as_strings_returns_invalid_value_error()
    {
        var emailsCode = AttributeCode.Create("emails");
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = emailsCode,
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("Emails")
        });
        var schema = await GetSchemaAsync();

        const string json = """
            [
                {"value":"alice@example.com","primary":"true"},
                {"value":"bob@example.com","primary":"true"}
            ]
            """;
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["emails"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse(
            "a \"primary\":\"true\" string, after lenient parsing, counts towards the primary total the same as the boolean literal");
        result.ErrorDetail.ShouldBe("The attribute 'emails' has more than one entry marked primary, and only one entry can be primary.");
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }

    [Fact]
    public async Task Map_with_a_nested_primary_sub_attribute_leaves_it_unchanged()
    {
        var emailsCode = AttributeCode.Create("emails");
        var detailsType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean),
            [AttributeCode.Create("details")] = ComplexAttributeProperty.Of(detailsType)
        });
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = emailsCode,
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("Emails")
        });
        var schema = await GetSchemaAsync();

        const string json = """
            [
                {"value":"alice@example.com","primary":false,"details":{"primary":"string-value-one"}},
                {"value":"bob@example.com","primary":true,"details":{"primary":"string-value-two"}}
            ]
            """;
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["emails"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(emailsCode, out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        var list = attr!.UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        list!.Count.ShouldBe(2);

        var first = list[0].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        first!["primary"].ShouldBe(false);
        var firstDetails = first!["details"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        firstDetails!["primary"].ShouldBe("string-value-one");

        var second = list[1].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        second!["primary"].ShouldBe(true);
        var secondDetails = second!["details"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        secondDetails!["primary"].ShouldBe("string-value-two");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public async Task Map_with_one_primary_email_leaves_entries_unchanged(bool? primary)
    {
        var emailsCode = AttributeCode.Create("emails");
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = emailsCode,
            AttributeType = new ListAttributeType(complexType),
            Description = AttributeDescription.Create("Emails")
        });
        var schema = await GetSchemaAsync();

        var primaryJson = primary is null
            ? ""
            : $",\"primary\":{primary.Value.ToString().ToLowerInvariant()}";
        var json = $$"""
            [
                {"value":"alice@example.com"{{primaryJson}}},
                {"value":"bob@example.com"}
            ]
            """;
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["emails"] = JsonDocument.Parse(json).RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(emailsCode, out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        var list = attr!.UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>();
        list!.Count.ShouldBe(2);

        var first = list[0].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        if (primary is null)
        {
            first!.ContainsKey("primary").ShouldBeFalse();
        }
        else
        {
            first!["primary"].ShouldBe(true);
        }

        var second = list[1].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>();
        second!.ContainsKey("primary").ShouldBeFalse();
    }

    [Fact]
    public async Task IntegerAttributeMapsToAttributeValueWithIntValue()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("logincount"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Integer),
            Description = AttributeDescription.Create("Login count")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["logincount"] = JsonDocument.Parse("42").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(AttributeCode.Create("logincount"), out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        attr!.UntypedValue.ShouldBe(42);
    }

    [Fact]
    public async Task DecimalAttributeMapsToAttributeValueWithDecimalValue()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("score"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Decimal),
            Description = AttributeDescription.Create("Score")
        });
        var schema = await GetSchemaAsync();

        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["score"] = JsonDocument.Parse("9.5").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Attributes.ShouldNotBeNull();
        result.Attributes.TryGet(AttributeCode.Create("score"), out var attr).ShouldBeTrue();
        _ = attr.ShouldNotBeNull();
        attr!.UntypedValue.ShouldBe(9.5m);
    }

    [Fact]
    public void UnknownAttributeReturnsError()
    {
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["unknownfield"] = JsonDocument.Parse("\"value\"").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, null);

        result.IsSuccess.ShouldBeFalse();
        _ = result.ErrorDetail.ShouldNotBeNull();
    }

    [Fact]
    public async Task InvalidValueTypeForAttributeReturnsError()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("age"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Integer),
            Description = AttributeDescription.Create("Age")
        });
        var schema = await GetSchemaAsync();

        // Passing a string value for an Integer attribute
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["age"] = JsonDocument.Parse("\"not-a-number\"").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse();
        _ = result.ErrorDetail.ShouldNotBeNull();
    }

    [Fact]
    public void NullSchemaRejectsUserName()
    {
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            UserName = "alice"
        };

        var result = ScimRequestMapper.Map(request, null);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorDetail.ShouldBe("userName is not defined in the schema.");
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }

    [Fact]
    public void NullSchemaWithExtraAttributesReturnsError()
    {
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                ["customfield"] = JsonDocument.Parse("\"value\"").RootElement
            }
        };

        var result = ScimRequestMapper.Map(request, null);

        result.IsSuccess.ShouldBeFalse();
        _ = result.ErrorDetail.ShouldNotBeNull();
    }

    [Fact]
    public async Task NonUniqueUserNameAttributeReturnsError()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("username"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("User login name"),
            IsUnique = false
        });
        var schema = await GetSchemaAsync();
        var request = new ScimUserRequest { Schemas = [ScimConstants.UserSchemaUrn], UserName = "alice" };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorDetail.ShouldBe("userName attribute must be configured as unique.");
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }

    [Fact]
    public async Task UserNameNotInSchemaReturnsError()
    {
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("nickname"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("Nickname")
        });
        var schema = await GetSchemaAsync();
        var request = new ScimUserRequest { Schemas = [ScimConstants.UserSchemaUrn], UserName = "alice" };

        var result = ScimRequestMapper.Map(request, schema);

        result.IsSuccess.ShouldBeFalse();
        result.ErrorDetail.ShouldBe("userName is not defined in the schema.");
        result.ErrorScimType.ShouldBe(ScimConstants.ErrorTypes.InvalidValue);
    }
}
