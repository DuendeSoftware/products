// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Scim;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimSchemasEndpointTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string ListRoute = "/scim/Schemas";
    private const string UserSchemaUrn = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchemaUrn = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private readonly ScimFixture Fixture = new(output, serverFixture);

    [Fact]
    public async Task list_includes_User_schema()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync(ListRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("totalResults").GetInt32().ShouldBeGreaterThan(0);
        var resources = body.RootElement.GetProperty("Resources").EnumerateArray().ToList();
        resources.ShouldContain(s => s.GetProperty("id").GetString() == UserSchemaUrn);
    }

    [Fact]
    public async Task get_User_schema_includes_userName_attribute()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        body.RootElement.GetProperty("id").GetString().ShouldBe(UserSchemaUrn);
        body.RootElement.GetProperty("name").GetString().ShouldBe("User");
        var attributes = body.RootElement.GetProperty("attributes").EnumerateArray().ToList();
        attributes.ShouldContain(a => a.GetProperty("name").GetString() == "userName");
    }

    [Fact]
    public async Task get_User_schema_userName_is_required_with_server_uniqueness()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var userName = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "userName");
        userName.GetProperty("required").GetBoolean().ShouldBeTrue();
        userName.GetProperty("uniqueness").GetString().ShouldBe("server");
    }

    [Fact]
    public async Task get_User_schema_includes_required_dynamic_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync(
            "employeeNumber",
            ScalarDataType.String,
            "Employee number",
            isUnique: false,
            isRequired: true);

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var employeeNumber = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "employeeNumber");
        employeeNumber.GetProperty("required").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_user_schema_reports_case_exact_true_for_case_exact_string_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRef",
            new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive),
            "External reference");

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var externalRef = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "externalRef");
        externalRef.GetProperty("caseExact").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_user_schema_reports_case_exact_true_for_list_of_case_exact_string_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterComplexAttributeDefinitionAsync(
            "externalRefs",
            new ListAttributeType(new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive)),
            "External references");

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var externalRefs = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "externalRefs");
        externalRefs.GetProperty("multiValued").GetBoolean().ShouldBeTrue();
        externalRefs.GetProperty("caseExact").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_user_schema_reports_case_exact_false_for_non_case_exact_string_attribute()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var department = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "department");
        department.GetProperty("caseExact").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Get_group_schema_reports_case_exact_true_for_external_id()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{GroupSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var externalId = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "externalId");
        externalId.GetProperty("caseExact").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Get_group_schema_reports_case_exact_false_for_display_name()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{GroupSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var displayName = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "displayName");
        displayName.GetProperty("caseExact").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Get_group_schema_members_sub_attributes_report_uniqueness_and_case_exact()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{GroupSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "members");
        members.GetProperty("uniqueness").GetString().ShouldBe("none");
        var subAttributes = members.GetProperty("subAttributes").EnumerateArray().ToList();
        foreach (var subAttribute in subAttributes)
        {
            subAttribute.GetProperty("uniqueness").GetString().ShouldBe("none");
            subAttribute.GetProperty("caseExact").GetBoolean().ShouldBeFalse();
        }
    }

    [Fact]
    public async Task get_User_schema_includes_password_when_ChangePassword_enabled()
    {
        Fixture.ConfigureScimCapabilities += opts => opts.ChangePassword = true;
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var password = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "password");
        password.GetProperty("mutability").GetString().ShouldBe("writeOnly");
        password.GetProperty("returned").GetString().ShouldBe("never");
    }

    [Fact]
    public async Task get_User_schema_excludes_password_when_ChangePassword_disabled()
    {
        Fixture.ConfigureScimCapabilities += opts => opts.ChangePassword = false;
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var attributes = body.RootElement.GetProperty("attributes").EnumerateArray().ToList();
        attributes.ShouldNotContain(a => a.GetProperty("name").GetString() == "password");
    }

    [Fact]
    public async Task get_User_schema_meta_has_location()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var meta = body.RootElement.GetProperty("meta");
        meta.GetProperty("resourceType").GetString().ShouldBe("Schema");
        ShouldlyExtensions.ShouldContain(meta.GetProperty("location").GetString()!, UserSchemaUrn);
    }

    [Fact]
    public async Task get_User_schema_returns_complete_default_schema_without_duplicates()
    {
        Fixture.ConfigureScimCapabilities += options => options.ChangePassword = true;
        await Fixture.InitializeAsync();
        await Fixture.RegisterScimUserSchemaAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var attributes = body.RootElement.GetProperty("attributes").EnumerateArray().ToList();
        // ChangePassword is enabled, so the endpoint injects the capability-driven
        // "password" attribute; it omits externalId, which is a common attribute.
        // active is always listed, independent of the profile schema.
        attributes.Count.ShouldBe(DefaultScimUserSchema.AttributeDefinitions.Count + 1);
        attributes.Select(attribute => attribute.GetProperty("name").GetString())
            .Distinct(StringComparer.OrdinalIgnoreCase).Count().ShouldBe(attributes.Count);

        var name = attributes.Single(attribute => attribute.GetProperty("name").GetString() == "name");
        name.GetProperty("type").GetString().ShouldBe("complex");
        name.GetProperty("subAttributes").GetArrayLength().ShouldBe(6);

        var profileUrl = attributes.Single(attribute => attribute.GetProperty("name").GetString() == "profileUrl");
        profileUrl.GetProperty("type").GetString().ShouldBe("string");
    }

    [Fact]
    public async Task get_User_schema_preserves_custom_mapper_metadata_for_userName()
    {
        Fixture.ConfigureServices += services =>
            services.AddSingleton<IScimSchemaMapper, CustomScimSchemaMapper>();
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var userName = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(attribute => attribute.GetProperty("name").GetString() == "userName");
        userName.GetProperty("description").GetString().ShouldBe("Mapped by the custom mapper.");
        userName.GetProperty("required").GetBoolean().ShouldBeTrue();
        userName.GetProperty("uniqueness").GetString().ShouldBe("server");
    }

    [Fact]
    public async Task get_User_schema_names_attributes_by_profile_code_when_mapper_renames_them()
    {
        Fixture.ConfigureServices += services =>
            services.AddSingleton<IScimSchemaMapper, RenamingScimSchemaMapper>();
        Fixture.ConfigureScimCapabilities += opts => opts.ChangePassword = false;
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var names = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Select(attribute => attribute.GetProperty("name").GetString())
            .ToList();
        names.Order(StringComparer.Ordinal).ShouldBe(["active", "department", "userName"]);
    }

    [Fact]
    public async Task get_User_schema_forces_rfc_characteristics_on_userName_and_keeps_mapper_metadata()
    {
        Fixture.ConfigureServices += services =>
            services.AddSingleton<IScimSchemaMapper, RfcViolatingScimSchemaMapper>();
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var userName = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(attribute => attribute.GetProperty("name").GetString() == "userName");
        userName.GetProperty("type").GetString().ShouldBe("string");
        userName.GetProperty("required").GetBoolean().ShouldBeTrue();
        userName.GetProperty("uniqueness").GetString().ShouldBe("server");
        userName.GetProperty("mutability").GetString().ShouldBe("readWrite");
        userName.GetProperty("multiValued").GetBoolean().ShouldBeFalse();
        userName.TryGetProperty("subAttributes", out _).ShouldBeFalse();
        userName.GetProperty("returned").GetString().ShouldBe("always");
        userName.GetProperty("caseExact").GetBoolean().ShouldBeTrue();
        userName.GetProperty("description").GetString().ShouldBe("Mapped.");
    }

    [Fact]
    public async Task get_User_schema_omits_externalId_backing_definition()
    {
        await Fixture.InitializeAsync();
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "External id");
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var names = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Select(attribute => attribute.GetProperty("name").GetString())
            .ToList();
        names.ShouldNotContain(name => string.Equals(name, "externalId", StringComparison.OrdinalIgnoreCase));
        names.ShouldContain("department");
    }

    [Fact]
    public async Task get_unknown_schema_returns_404()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/urn:unknown:schema");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task get_User_schema_includes_active_matching_rfc_7643()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var active = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "active");
        active.GetProperty("type").GetString().ShouldBe("boolean");
        active.GetProperty("multiValued").GetBoolean().ShouldBeFalse();
        active.GetProperty("description").GetString().ShouldBe("A Boolean value indicating the User's administrative status.");
        active.GetProperty("required").GetBoolean().ShouldBeFalse();
        active.GetProperty("mutability").GetString().ShouldBe("readWrite");
        active.GetProperty("returned").GetString().ShouldBe("default");
        // RFC 7643 §2.3.2: a boolean has no case sensitivity or uniqueness.
        active.TryGetProperty("caseExact", out _).ShouldBeFalse();
        active.TryGetProperty("uniqueness", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task registering_a_custom_active_attribute_on_the_user_profile_schema_is_rejected()
    {
        await Fixture.InitializeAsync();
        var schemaAdmin = Fixture.Services.GetRequiredService<ISchemaAdmin>();
        var ct = TestContext.Current.CancellationToken;

        var getResult = await schemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(new AttributeDefinition
        {
            Code = AttributeCode.Create("active"),
            AttributeType = new ScalarAttributeType(ScalarDataType.Boolean),
            Description = AttributeDescription.Create("Custom active-like attribute")
        });

        var saveResult = getResult.Found
            ? await schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await schemaAdmin.CreateAsync(schema, ct);

        saveResult.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Get_group_schema_lists_type_as_a_members_sub_attribute()
    {
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.GetAsync($"{ListRoute}/{GroupSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var members = body.RootElement.GetProperty("attributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "members");
        var type = members.GetProperty("subAttributes").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "type");
        type.GetProperty("type").GetString().ShouldBe("string");
        type.GetProperty("mutability").GetString().ShouldBe("immutable");
        type.GetProperty("canonicalValues").EnumerateArray().Select(v => v.GetString()).ShouldBe(["User", "Group"]);
    }

    public async ValueTask DisposeAsync()
    {
        await Fixture.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed class RenamingScimSchemaMapper : IScimSchemaMapper
    {
        public ScimSchemaAttributeModel Map(Duende.IdentityServer.DataExtensions.AttributeDefinition definition) =>
            new()
            {
                Name = "renamed_" + definition.Code.Value,
                Type = "string"
            };
    }

    private sealed class RfcViolatingScimSchemaMapper : IScimSchemaMapper
    {
        public ScimSchemaAttributeModel Map(Duende.IdentityServer.DataExtensions.AttributeDefinition definition) =>
            new()
            {
                Name = definition.Code.Value,
                Type = "integer",
                MultiValued = true,
                SubAttributes = [new ScimSchemaAttributeModel { Name = "part", Type = "string" }],
                Mutability = "readOnly",
                Required = false,
                Uniqueness = "none",
                Returned = "always",
                CaseExact = true,
                Description = "Mapped."
            };
    }

    private sealed class CustomScimSchemaMapper : IScimSchemaMapper
    {
        public ScimSchemaAttributeModel Map(Duende.IdentityServer.DataExtensions.AttributeDefinition definition) =>
            new()
            {
                Name = definition.Code.Value,
                Type = "string",
                Description = "Mapped by the custom mapper."
            };
    }
}
