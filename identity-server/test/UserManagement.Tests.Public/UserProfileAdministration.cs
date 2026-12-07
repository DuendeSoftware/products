// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Platform.UserManagement.Fixtures;
using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Authentication.External;
using Duende.UserManagement.Authentication.Otp;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;

using Duende.IdentityServer.Models;

namespace Duende.Platform.UserManagement;

public sealed class UserProfileAdministration : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly List<ExternalAuthenticatorAddress> _externalAuthenticatorAddresses = [.. TestData.SubjectIdTypes.Select(TestData.CreateExternalAuthenticatorAddress)];
    private readonly List<OtpAddress> _otpAddresses = [.. TestData.SubjectIdTypes.Select(TestData.CreateOtpAddress)];
    private IUserProfileAdmin _admin = null!;
    private IUserAdmin _userAdmin = null!;
    private ISchemaAdmin _schemaAdmin = null!;
    private ServiceProvider _serviceProvider = null!;

    public static TheoryData<string> AttributeNames { get; } = [.. TestData.CreateAttributeDefinitions().Select(d => d.Code.ToString())];

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _admin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _userAdmin = _serviceProvider.GetRequiredService<IUserAdmin>();
        _externalAuthenticatorAddresses.Count.ShouldBeGreaterThan(1);
        _otpAddresses.Count.ShouldBeGreaterThan(1);
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    [Fact]
    public async Task Can_add_user()
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);

        var subjectId = UserSubjectId.New();
        var createResult = await _admin.CreateAsync(subjectId, attributes, _ct);

        createResult.IsSuccess.ShouldBeTrue();
        var user = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        user.Schema.AttributeDefinitions.Keys.ShouldBe(schema.AttributeDefinitions.Keys, ignoreOrder: true);
        user.Attributes.Values.ShouldBe(attributes, ignoreOrder: true);
    }

    [Fact]
    public async Task Create_with_existing_subject_returns_already_exists()
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        var secondAttributes = TestData.CreateAttributes(schema);
        var result = await _admin.CreateAsync(subjectId, secondAttributes, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == StorageErrorCodes.AlreadyExists);
    }

    [Fact]
    public async Task Cannot_add_two_users_with_the_same_unique_attributes()
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);
        (await _admin.CreateAsync(UserSubjectId.New(), attributes, _ct)).IsSuccess.ShouldBeTrue();

        var result = await _admin.CreateAsync(UserSubjectId.New(), attributes, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == StorageErrorCodes.DuplicateValue);
    }

    [Fact]
    public async Task Create_with_two_unique_attributes_names_the_conflicting_one()
    {
        var emailAttr = AttributeCode.Create("unique_email");
        var usernameAttr = AttributeCode.Create("unique_username");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = emailAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Email"), IsUnique = true, IsQueryable = true },
            _ct);
        await AddDefinitionAsync(
            new AttributeDefinition { Code = usernameAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Username"), IsUnique = true, IsQueryable = true },
            _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attrs1 = new AttributeValueCollection(schema);
        attrs1.Set(emailAttr, "shared@example.com");
        attrs1.Set(usernameAttr, "alice");
        (await _admin.CreateAsync(UserSubjectId.New(), attrs1, _ct)).IsSuccess.ShouldBeTrue();

        // bob collides only on the username, not the email
        var attrs2 = new AttributeValueCollection(schema);
        attrs2.Set(emailAttr, "bob@example.com");
        attrs2.Set(usernameAttr, "alice");

        var result = await _admin.CreateAsync(UserSubjectId.New(), attrs2, _ct);

        result.IsSuccess.ShouldBeFalse();
        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Code.ShouldBe(StorageErrorCodes.DuplicateValue);
        error.PropertyNames.ShouldNotBeNull().ShouldContain(usernameAttr.Value);
    }

    [Fact]
    public async Task Concurrent_creates_for_the_same_subject_have_exactly_one_winner()
    {
        var subjectId = UserSubjectId.New();
        var schema = await _admin.GetSchemaAsync(_ct);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _admin.CreateAsync(subjectId, new AttributeValueCollection(schema), _ct)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        var losers = results.Where(r => !r.IsSuccess).ToList();
        losers.Count.ShouldBe(results.Length - 1);
        losers.ShouldAllBe(r => r.Errors.ShouldNotBeNull().Any(e => e.Code == StorageErrorCodes.AlreadyExists));
    }

    [Fact]
    public async Task Concurrent_creates_for_subject_with_existing_user_record_return_already_exists()
    {
        var subjectId = UserSubjectId.New();
        (await _userAdmin.Authenticators.TryAddAsync(subjectId, [TestData.CreateOtpAddress()], [], _ct)).ShouldNotBeNull();

        var schema = await _admin.GetSchemaAsync(_ct);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _admin.CreateAsync(subjectId, new AttributeValueCollection(schema), _ct)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        var losers = results.Where(r => !r.IsSuccess).ToList();
        losers.Count.ShouldBe(results.Length - 1);
        losers.ShouldAllBe(r => r.Errors.ShouldNotBeNull().Any(e => e.Code == StorageErrorCodes.AlreadyExists));
    }

    [Fact]
    public async Task Create_with_attribute_not_in_schema_returns_validation_failed()
    {
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);

        var result = await _admin.CreateAsync(UserSubjectId.New(), attributes, _ct);
        result.IsSuccess.ShouldBeTrue();

        var unknownCodeAttributes = new AttributeValueCollection();
        unknownCodeAttributes.Set(AttributeCode.Create("does_not_exist_in_schema"), "value");

        var failedResult = await _admin.CreateAsync(UserSubjectId.New(), unknownCodeAttributes, _ct);

        failedResult.IsSuccess.ShouldBeFalse();
        failedResult.Errors.ShouldNotBeNull();
        failedResult.Errors.ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task Unchanged_update_with_nested_int_and_date_values_succeeds()
    {
        var profileAttr = AttributeCode.Create("profile_detail");
        var complexType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("birth_date")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("joined_at")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        });
        await AddDefinitionAsync(
            new AttributeDefinition { Code = profileAttr, AttributeType = complexType, Description = AttributeDescription.Create("Profile detail") },
            _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(profileAttr, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["age"] = 42,
            ["birth_date"] = new DateOnly(1990, 1, 1),
            ["joined_at"] = new DateTimeOffset(2020, 6, 15, 12, 0, 0, TimeSpan.Zero)
        });
        var subjectId = UserSubjectId.New();
        var createResult = await _admin.CreateAsync(subjectId, attributes, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var beforeGet = await _admin.GetAsync(subjectId, _ct);
        beforeGet.Found.ShouldBeTrue();

        // An unchanged update must succeed: resubmitting the same nested int/date/date-time
        // values is accepted by the (outer-type-only) schema validation applied on write.
        var updateResult = await _admin.UpdateAsync(subjectId, beforeGet.Item.ShouldNotBeNull().ToUpdate(), beforeGet.Version!.Value, _ct);

        updateResult.Errors.ShouldBeNull();
        updateResult.IsSuccess.ShouldBeTrue();

        var afterGet = await _admin.GetAsync(subjectId, _ct);
        afterGet.Found.ShouldBeTrue();
        afterGet.Item.ShouldNotBeNull().Attributes[profileAttr].UntypedValue.ShouldBe(beforeGet.Item.ShouldNotBeNull().Attributes[profileAttr].UntypedValue);
    }

    [Fact]
    public async Task Unchanged_update_with_nested_boolean_and_decimal_values_in_a_list_of_complex_succeeds()
    {
        var membershipsAttr = AttributeCode.Create("memberships");
        var itemType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean),
            [AttributeCode.Create("rate")] = ComplexAttributeProperty.Of(ScalarDataType.Decimal),
            [AttributeCode.Create("seats")] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [AttributeCode.Create("since")] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [AttributeCode.Create("renewed_at")] = ComplexAttributeProperty.Of(ScalarDataType.DateTime)
        });
        await AddDefinitionAsync(
            new AttributeDefinition { Code = membershipsAttr, AttributeType = new ListAttributeType(itemType) },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(membershipsAttr, (IReadOnlyList<object>)new List<object>
        {
            new Dictionary<string, object>
            {
                ["primary"] = true,
                ["rate"] = 1.5m,
                ["seats"] = 3,
                ["since"] = new DateOnly(2020, 1, 2),
                ["renewed_at"] = new DateTimeOffset(2021, 3, 4, 5, 6, 7, TimeSpan.Zero)
            }
        });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();
        var beforeGet = await _admin.GetAsync(subjectId, _ct);

        var updateResult = await _admin.UpdateAsync(subjectId, beforeGet.Item.ShouldNotBeNull().ToUpdate(), beforeGet.Version!.Value, _ct);

        updateResult.Errors.ShouldBeNull();
        updateResult.IsSuccess.ShouldBeTrue();
    }

    [Theory]
    [InlineData("complex", "unknown property")]
    [InlineData("complex", "wrong type")]
    [InlineData("list", "unknown property")]
    [InlineData("list", "wrong type")]
    public async Task Cannot_add_user_with_an_unknown_or_wrongly_typed_nested_value_set_through_a_loaded_attribute_value(string shape, string problem)
    {
        var code = AttributeCode.Create("detail");
        var detailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        await AddDefinitionAsync(
            new AttributeDefinition { Code = code, AttributeType = shape == "list" ? new ListAttributeType(detailType) : detailType },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        IReadOnlyDictionary<string, object> detail = problem == "unknown property"
            ? new Dictionary<string, object> { ["bogus"] = "x" }
            : new Dictionary<string, object> { ["age"] = "abc" };
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(shape == "list"
            ? AttributeValue.Load(code, (IReadOnlyList<object>)new List<object> { null!, detail })
            : AttributeValue.Load(code, detail));

        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, _ct);

        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Code.ShouldBe(StorageErrorCodes.ValidationFailed);
        if (shape == "list")
        {
            error.Message.ShouldContain("index 0");
            error.Message.ShouldContain("index 1");
        }

        (await _admin.GetAsync(subjectId, _ct)).Found.ShouldBeFalse();
    }

    [Fact]
    public async Task Cannot_update_user_to_a_wrongly_typed_nested_value_set_through_a_loaded_attribute_value()
    {
        var code = AttributeCode.Create("detail");
        await AddDefinitionAsync(
            new AttributeDefinition
            {
                Code = code,
                AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
                })
            },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var original = new AttributeValueCollection(schema);
        original.Set(code, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = 42 });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, original, _ct)).IsSuccess.ShouldBeTrue();
        var stored = await _admin.GetAsync(subjectId, _ct);
        var changed = new AttributeValueCollection(schema);
        changed.Set(AttributeValue.Load(code, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = "abc" }));

        var result = await _admin.UpdateAsync(subjectId, changed, stored.Version!.Value, _ct);

        result.Errors.ShouldNotBeNull().ShouldHaveSingleItem().Code.ShouldBe(StorageErrorCodes.ValidationFailed);
        var after = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        after.Attributes[code].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()
            .ShouldNotBeNull()["age"].ShouldBe(42);
    }

    private async Task<(AttributeCode StringCode, AttributeCode DetailCode, AttributeCode DetailsCode)> AddRejectionCaseDefinitionsAsync(Ct ct)
    {
        var stringCode = AttributeCode.Create("handle");
        var detailCode = AttributeCode.Create("rejection_detail");
        var detailsCode = AttributeCode.Create("rejection_details");
        var detailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("age")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
        });
        await AddDefinitionAsync(new AttributeDefinition { Code = stringCode, AttributeType = new ScalarAttributeType(ScalarDataType.String) }, ct);
        await AddDefinitionAsync(new AttributeDefinition { Code = detailCode, AttributeType = detailType }, ct);
        await AddDefinitionAsync(new AttributeDefinition { Code = detailsCode, AttributeType = new ListAttributeType(detailType) }, ct);
        return (stringCode, detailCode, detailsCode);
    }

    public static IEnumerable<object[]> Rejection_cases()
    {
        var stringCode = AttributeCode.Create("handle");
        var detailCode = AttributeCode.Create("rejection_detail");
        var detailsCode = AttributeCode.Create("rejection_details");
        yield return ["unknown nested property", AttributeValue.Load(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["bogus"] = "x" })];
        yield return ["wrongly typed nested value", AttributeValue.Load(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = "abc" })];
        yield return ["wrongly typed list element", AttributeValue.Load(detailsCode, (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = "abc" } })];
        yield return ["nested null", AttributeValue.Load(detailCode, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = null! })];
        yield return ["list-element null", AttributeValue.Load(detailsCode, (IReadOnlyList<object>)new List<object> { null! })];
        yield return ["null inside a list element's dictionary", AttributeValue.Load(detailsCode, (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = null! } })];
        yield return ["top-level string holding null", AttributeValue.Load<string>(stringCode, null!)];
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task Create_with_a_non_compliant_value_built_through_load_is_rejected_and_stores_nothing(string name, AttributeValue value)
    {
        await AddRejectionCaseDefinitionsAsync(_ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(value);

        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed, name);

        (await _admin.GetAsync(subjectId, _ct)).Found.ShouldBeFalse(name);
    }

    [Theory]
    [MemberData(nameof(Rejection_cases))]
    public async Task Update_with_a_non_compliant_value_built_through_load_is_rejected_and_leaves_the_user_unchanged(string name, AttributeValue value)
    {
        var (stringCode, _, _) = await AddRejectionCaseDefinitionsAsync(_ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var original = new AttributeValueCollection(schema);
        original.Set(stringCode, "original-handle");

        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, original, _ct)).IsSuccess.ShouldBeTrue(name);
        var stored = await _admin.GetAsync(subjectId, _ct);

        var changed = new AttributeValueCollection(schema);
        changed.Set(stringCode, "original-handle");
        changed.Set(value);

        var result = await _admin.UpdateAsync(subjectId, changed, stored.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse(name);
        result.Errors.ShouldNotBeNull(name).ShouldContain(e => e.Code == StorageErrorCodes.ValidationFailed, name);

        var after = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull(name);
        after.Attributes[stringCode].UntypedValue.ShouldBe("original-handle", name);
    }

    [Fact]
    public async Task Can_get_user_by_SubjectId()
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        var result = await _admin.GetAsync(subjectId, _ct);

        result.Found.ShouldBeTrue();
        result.Version.ShouldNotBeNull();
        result.Item.ShouldNotBeNull().Schema.AttributeDefinitions.Keys.ShouldBe(schema.AttributeDefinitions.Keys, ignoreOrder: true);
        result.Item.ShouldNotBeNull().Attributes.Values.ShouldBe(attributes, ignoreOrder: true);
    }

    [Fact]
    public async Task Get_with_unknown_subject_returns_not_found()
    {
        var result = await _admin.GetAsync(UserSubjectId.New(), _ct);

        result.Found.ShouldBeFalse();
        result.Item.ShouldBeNull();
        result.Version.ShouldBeNull();
    }

    [Fact]
    public async Task Cannot_get_removed_user()
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();
        (await _userAdmin.TryRemoveAsync(subjectId, _ct)).ShouldBeTrue();

        var result = await _admin.GetAsync(subjectId, _ct);

        result.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task Update_succeeds_and_returns_incremented_version()
    {
        var nameAttr = AttributeCode.Create("update_name");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = nameAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Name") },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(nameAttr, "before");
        var subjectId = UserSubjectId.New();
        var createResult = await _admin.CreateAsync(subjectId, attributes, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var update = new AttributeValueCollection(schema);
        update.Set(nameAttr, "after");
        var updateResult = await _admin.UpdateAsync(subjectId, update, createResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue();
        updateResult.Version!.Value.ShouldBe(createResult.Version!.Value + 1);
        var getResult = await _admin.GetAsync(subjectId, _ct);
        getResult.Item.ShouldNotBeNull().Attributes[nameAttr].UntypedValue.ShouldBe("after");
    }

    [Fact]
    public async Task Update_with_stale_version_returns_version_conflict_and_leaves_profile_unchanged()
    {
        var nameAttr = AttributeCode.Create("stale_name");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = nameAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Name") },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(nameAttr, "original");
        var subjectId = UserSubjectId.New();
        var createResult = await _admin.CreateAsync(subjectId, attributes, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var update = new AttributeValueCollection(schema);
        update.Set(nameAttr, "changed");
        var staleVersion = (DataVersion)(createResult.Version!.Value + 42);

        var result = await _admin.UpdateAsync(subjectId, update, staleVersion, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == StorageErrorCodes.VersionConflict);

        var getResult = await _admin.GetAsync(subjectId, _ct);
        getResult.Item.ShouldNotBeNull().Attributes[nameAttr].UntypedValue.ShouldBe("original");
    }

    [Fact]
    public async Task Update_with_unknown_subject_returns_not_found()
    {
        var schema = await _admin.GetSchemaAsync(_ct);
        var update = new AttributeValueCollection(schema);

        var result = await _admin.UpdateAsync(UserSubjectId.New(), update, (DataVersion)1, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeNull();
        result.Errors.ShouldContain(e => e.Code == StorageErrorCodes.NotFound);
    }

    [Fact]
    public async Task Update_to_a_value_already_used_by_another_profile_returns_duplicate_value_naming_the_attribute()
    {
        var uniqueAttr = AttributeCode.Create("update_unique_email");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = uniqueAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Email"), IsUnique = true, IsQueryable = true },
            _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attrs1 = new AttributeValueCollection(schema);
        attrs1.Set(uniqueAttr, "taken@example.com");
        (await _admin.CreateAsync(UserSubjectId.New(), attrs1, _ct)).IsSuccess.ShouldBeTrue();

        var attrs2 = new AttributeValueCollection(schema);
        attrs2.Set(uniqueAttr, "mine@example.com");
        var subjectId = UserSubjectId.New();
        var createResult = await _admin.CreateAsync(subjectId, attrs2, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var update = new AttributeValueCollection(schema);
        update.Set(uniqueAttr, "taken@example.com");

        var result = await _admin.UpdateAsync(subjectId, update, createResult.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Code.ShouldBe(StorageErrorCodes.DuplicateValue);
        error.PropertyNames.ShouldNotBeNull().ShouldContain(uniqueAttr.Value);
    }

    [Theory]
    [MemberData(nameof(AttributeNames))]
    public async Task Can_get_by_attribute(string AttributeCode)
    {
        await TestData.AddAttributeDefinitions(_schemaAdmin, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = TestData.CreateAttributes(schema);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();
        var attribute = attributes.Single(a => a.Code.ToString() == AttributeCode);

        var user = await _admin.GetByAttributeAsync(attribute.Code, attribute.UntypedValue, _ct);

        user.Item.ShouldNotBeNull().SubjectId.ShouldBe(subjectId);
    }

    [Fact]
    public async Task GetByAttributeAsync_on_non_unique_attribute_returns_not_found()
    {
        var attr = AttributeCode.Create("non_unique_lookup");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = attr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Not unique"), IsUnique = false },
            _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(attr, "some-value");
        (await _admin.CreateAsync(UserSubjectId.New(), attributes, _ct)).IsSuccess.ShouldBeTrue();

        var result = await _admin.GetByAttributeAsync(attr, "some-value", _ct);

        result.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task GetByAttributeAsync_parses_a_string_datetime_lookup_value_as_input()
    {
        var stampAttr = AttributeCode.Create("unique_stamp");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = stampAttr, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), Description = AttributeDescription.Create("Unique stamp"), IsUnique = true },
            _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        var stamp = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        attributes.Set(stampAttr, stamp);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        (await _admin.GetByAttributeAsync(stampAttr, "2026-01-01T10:00:00", _ct)).Item!.SubjectId.ShouldBe(subjectId, "no offset is read as UTC");
        (await _admin.GetByAttributeAsync(stampAttr, "2026-01-01T10:00:00Z", _ct)).Item!.SubjectId.ShouldBe(subjectId);
        (await _admin.GetByAttributeAsync(stampAttr, "2026-01-01T12:00:00+02:00", _ct)).Item!.SubjectId.ShouldBe(subjectId);
        (await _admin.GetByAttributeAsync(stampAttr, stamp, _ct)).Item!.SubjectId.ShouldBe(subjectId);
        (await _admin.GetByAttributeAsync(stampAttr, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
    }

    [Fact]
    public async Task Create_with_a_value_already_used_under_the_same_unique_attribute_returns_duplicate_value()
    {
        // A create can no longer spell the attribute code differently from the schema at all
        // (UserProfileRepository.ValidateNames rejects it as validation_failed before duplicate
        // detection runs); case-insensitive lookup of an existing value is covered separately by
        // GetByAttributeAsync_finds_the_profile_regardless_of_the_attribute_codes_casing below.
        var uniqueAttr = AttributeCode.Create("external_id");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = uniqueAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("External id"), IsUnique = true, IsQueryable = true },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);

        var first = new AttributeValueCollection(schema);
        first.Set(uniqueAttr, "x");
        (await _admin.CreateAsync(UserSubjectId.New(), first, _ct)).IsSuccess.ShouldBeTrue();

        var second = new AttributeValueCollection(schema);
        second.Set(uniqueAttr, "x");
        var result = await _admin.CreateAsync(UserSubjectId.New(), second, _ct);

        result.IsSuccess.ShouldBeFalse();
        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Code.ShouldBe(StorageErrorCodes.DuplicateValue);
        error.PropertyNames.ShouldNotBeNull().ShouldContain(uniqueAttr.Value);
    }

    [Fact]
    public async Task GetByAttributeAsync_finds_the_profile_regardless_of_the_attribute_codes_casing()
    {
        var uniqueAttr = AttributeCode.Create("external_id");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = uniqueAttr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("External id"), IsUnique = true, IsQueryable = true },
            _ct);
        var schema = await _admin.GetSchemaAsync(_ct);

        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("external_id"), "x");
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        var found = await _admin.GetByAttributeAsync(AttributeCode.Create("EXTERNAL_ID"), "x", _ct);

        found.Item.ShouldNotBeNull().SubjectId.ShouldBe(subjectId);
    }

    [Fact]
    public async Task QueryAsync_with_unknown_attribute_throws_unknown_attribute()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<UserProfileFilter, UserProfileSortField>
                {
                    Filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("no_such_attribute eq \"x\"")
                },
                _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
    }

    [Fact]
    public async Task QueryAsync_with_non_queryable_attribute_throws_attribute_not_queryable()
    {
        var attr = AttributeCode.Create("not_queryable_attr");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = attr, AttributeType = new ScalarAttributeType(ScalarDataType.String), Description = AttributeDescription.Create("Not queryable"), IsQueryable = false },
            _ct);

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<UserProfileFilter, UserProfileSortField>
                {
                    Filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("not_queryable_attr eq \"x\"")
                },
                _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.AttributeNotQueryable);
    }

    [Fact]
    public async Task QueryAsync_with_mistyped_filter_syntax_reports_no_field()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<UserProfileFilter, UserProfileSortField>
                {
                    Filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("((( not a valid expression")
                },
                _ct));

        ex.Field.ShouldBeNull();
    }

    [Fact]
    public async Task QueryAsync_matches_created_at_case_insensitively()
    {
        await AddNonUniqueSchema(_ct);
        _ = await AddUserWithName("CaseInsensitiveCreatedAt", _ct);

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("Created_At pr");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Can_query_all_users()
    {
        await AddNonUniqueSchema(_ct);
        var subjectId1 = await AddUserWithName("Alice", _ct);
        var subjectId2 = await AddUserWithName("Bob", _ct);

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField>(), _ct);

        result.Results.Count.ShouldBeGreaterThanOrEqualTo(2);
        result.Results.ShouldAllBe(user => user.Schema.AttributeDefinitions.ContainsKey(AttributeCode.Create("name")));
        result.Results.ShouldContain(u => u.SubjectId == subjectId1);
        result.Results.ShouldContain(u => u.SubjectId == subjectId2);
    }

    [Fact]
    public async Task Can_query_with_filter()
    {
        await AddNonUniqueSchema(_ct);
        var target = await AddUserWithName("FilterTarget", _ct);
        _ = await AddUserWithName("Other", _ct);
        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("name eq \"FilterTarget\"");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == target);
        result.Results.ShouldNotContain(u => u.Attributes[AttributeCode.Create("name")].UntypedValue as string == "Other");
    }

    [Fact]
    public async Task Can_query_with_paging()
    {
        await AddNonUniqueSchema(_ct);
        _ = await AddUserWithName("Page1", _ct);
        _ = await AddUserWithName("Page2", _ct);
        _ = await AddUserWithName("Page3", _ct);

        var page1 = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Range = DataRange.FromPage(1, 2) }, _ct);
        var page2 = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Range = DataRange.FromPage(2, 2) }, _ct);

        page1.Results.Count.ShouldBe(2);
        page2.Results.Count.ShouldBeGreaterThanOrEqualTo(1);
        page1.Results.Select(u => u.SubjectId).Intersect(page2.Results.Select(u => u.SubjectId)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Can_query_with_sort()
    {
        await AddNonUniqueSchema(_ct);
        _ = await AddUserWithName("Charlie", _ct);
        _ = await AddUserWithName("Alice", _ct);
        _ = await AddUserWithName("Bob", _ct);
        var sort = SortBy.Attribute(AttributeCode.Create("name"));

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = sort }, _ct);

        var names = result.Results.Select(u => u.Attributes[AttributeCode.Create("name")].UntypedValue as string).ToList();
        names.ShouldBe(names.Order().ToList());
    }

    [Fact]
    public async Task Query_with_undefined_sort_direction_on_attribute_fails_with_invalid_query()
    {
        await AddNonUniqueSchema(_ct);
        _ = await AddUserWithName("Dave", _ct);
        var sort = SortBy.Attribute(AttributeCode.Create("name"), (Duende.IdentityServer.Models.SortDirection)99);

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = sort }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.NotSupported);
    }

    [Fact]
    public async Task Query_with_undefined_sort_direction_on_typed_field_fails_with_invalid_query()
    {
        var sort = SortBy.Field(UserProfileSortField.Active, (Duende.IdentityServer.Models.SortDirection)99);

        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = sort }, _ct));

        ex.Reason.ShouldBe(InvalidQueryReason.NotSupported);
    }

    [Fact]
    public async Task Can_query_with_attribute_projection()
    {
        await AddNonUniqueSchema(_ct);
        _ = await AddUserWithName("Projected", _ct);
        var projectedNames = new HashSet<AttributeCode> { AttributeCode.Create("name") };

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField>(), projectedNames, _ct);

        result.Results.Count.ShouldBeGreaterThanOrEqualTo(1);
        foreach (var projection in result.Results)
        {
            projection.SubjectId.ShouldNotBe(default);
            foreach (var attr in projection.Attributes)
            {
                projectedNames.ShouldContain(attr.Code);
            }
        }
    }

    [Fact]
    public async Task Can_query_with_starts_with_filter_on_string()
    {
        await AddNonUniqueSchema(_ct);
        var target = await AddUserWithName("BobSmith", _ct);
        _ = await AddUserWithName("Alice", _ct);
        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("name sw \"Bob\"");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == target);
        result.Results.ShouldNotContain(u => u.Attributes[AttributeCode.Create("name")].UntypedValue as string == "Alice");
    }

    [Fact]
    public async Task Can_query_with_equality_filter_on_boolean()
    {
        var boolAttr = AttributeCode.Create("is_verified");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = boolAttr, AttributeType = new ScalarAttributeType(ScalarDataType.Boolean), Description = AttributeDescription.Create("Verified flag") }, _ct);
        var attrs = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        attrs.Set(boolAttr, true);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attrs, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("is_verified eq true");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == subjectId);
    }

    [Fact]
    public async Task Can_query_with_filter_on_integer()
    {
        var intAttr = AttributeCode.Create("age");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = intAttr, AttributeType = new ScalarAttributeType(ScalarDataType.Integer), Description = AttributeDescription.Create("Age") }, _ct);
        var attrs = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        attrs.Set(intAttr, 42);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attrs, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("age eq 42");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == subjectId);
    }

    [Fact]
    public async Task Can_query_with_filter_on_decimal()
    {
        var decAttr = AttributeCode.Create("score");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = decAttr, AttributeType = new ScalarAttributeType(ScalarDataType.Decimal), Description = AttributeDescription.Create("Score") }, _ct);
        var attrs = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        attrs.Set(decAttr, 99.5m);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attrs, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("score eq 99.5");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == subjectId);
    }

    [Fact]
    public async Task Can_query_with_filter_on_date()
    {
        var dateAttr = AttributeCode.Create("birthdate");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = dateAttr, AttributeType = new ScalarAttributeType(ScalarDataType.Date), Description = AttributeDescription.Create("Birth date") }, _ct);
        var attrs = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        attrs.Set(dateAttr, new DateOnly(1990, 6, 15));
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attrs, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("birthdate eq \"1990-06-15\"");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == subjectId);
    }

    [Fact]
    public async Task Can_query_with_filter_on_datetime()
    {
        var dtAttr = AttributeCode.Create("some_date");
        await AddDefinitionAsync(
            new AttributeDefinition { Code = dtAttr, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), Description = AttributeDescription.Create("some_date") }, _ct);
        var attrs = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        var timestamp = new DateTimeOffset(2024, 1, 15, 10, 30, 0, TimeSpan.Zero);
        attrs.Set(dtAttr, timestamp);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attrs, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("some_date eq \"2024-01-15T10:30:00Z\"");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == subjectId);
    }

    [Fact]
    public async Task Can_query_with_filter_created_at()
    {
        var schema = await _admin.GetSchemaAsync(_ct);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, new AttributeValueCollection(schema), _ct)).IsSuccess.ShouldBeTrue();

        var timeProvider = _serviceProvider.GetRequiredService<TimeProvider>();

        // This is the time the user was created. 
        var userCreationTime = timeProvider.GetUtcNow();

        // when filtering with created_at gt (now - 1 hour), the user should be included
        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create($"created_at gt \"{userCreationTime.AddHours(-1):s}\"");
        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);
        result.Results.ShouldContain(u => u.SubjectId == subjectId);

        // but when filtering with created_at gt (now + 1 hour), the user should not be included
        filter = (FilterBy<UserProfileFilter>)SearchExpression.Create($"created_at gt \"{userCreationTime.AddHours(1):s}\"");
        result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);
        result.Results.Count.ShouldBe(0);

    }

    [Fact]
    public async Task Can_query_complex_attribute_by_sub_property()
    {
        var emailAttr = AttributeCode.Create("email");
        var emailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(
            new AttributeDefinition { Code = emailAttr, AttributeType = emailType, Description = AttributeDescription.Create("Email address") }, _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attrs1 = new AttributeValueCollection(schema);
        attrs1.Set(emailAttr,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["value"] = "bob@example.com",
                ["type"] = "work",
                ["primary"] = true
            });
        var bobUserId = UserSubjectId.New();
        (await _admin.CreateAsync(bobUserId, attrs1, _ct)).IsSuccess.ShouldBeTrue();

        var attrs2 = new AttributeValueCollection(schema);
        attrs2.Set(emailAttr,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["value"] = "alice@other.com",
                ["type"] = "home",
                ["primary"] = false
            });
        (await _admin.CreateAsync(UserSubjectId.New(), attrs2, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("email.type eq \"work\" and email.primary eq true");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.Count.ShouldBe(1);
        result.Results.ShouldContain(u => u.SubjectId == bobUserId);
    }

    [Theory]
    [InlineData("emails[type eq \"work\" and primary eq true]", 1, true, "only bob has an email.type == work and email.primary == true")]
    [InlineData("emails[type eq \"home\" and primary eq true]", 0, false, "nobody has a home email that is primary")]
    [InlineData("emails[type eq \"work\"]", 2, true, "alice also has a work email")]
    [InlineData("emails.type eq \"work\"", 2, true, "we can find alice without bracket syntax")]
    [InlineData("emails.type eq \"work\" and emails.primary eq false", 2, true, "without bracket syntax, this query means: the user should have a work email and should have a non primary email")]
    [InlineData("emails[value co \"bob@\"]", 1, true, "only bob has an email that contains bob@")]
    public async Task Can_query_list_of_complex_attribute_by_sub_property(string query, int expectedCount, bool foundBob, string message)
    {
        var emailsAttr = AttributeCode.Create("emails");
        var emailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(
            new AttributeDefinition
            {
                Code = emailsAttr,
                AttributeType = new ListAttributeType(emailType),
                Description = AttributeDescription.Create("Email addresses")
            }, _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attrs1 = new AttributeValueCollection(schema);
        attrs1.Set(emailsAttr,
            (IReadOnlyList<object>)new List<object>
            {
                new Dictionary<string, object> { ["value"] = "bob@work.com", ["type"] = "work", ["primary"] = true },
                new Dictionary<string, object> { ["value"] = "bob@home.com", ["type"] = "home", ["primary"] = false }
            });
        var bobId = UserSubjectId.New();
        (await _admin.CreateAsync(bobId, attrs1, _ct)).IsSuccess.ShouldBeTrue();

        var attrs2 = new AttributeValueCollection(schema);
        attrs2.Set(emailsAttr,
            (IReadOnlyList<object>)new List<object>
            {
                new Dictionary<string, object> { ["value"] = "alice@work.com", ["type"] = "work", ["primary"] = false }
            });
        (await _admin.CreateAsync(UserSubjectId.New(), attrs2, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create(query);

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.Count.ShouldBe(expectedCount, message);
        if (foundBob)
        {
            result.Results.ShouldContain(u => u.SubjectId == bobId, message);
        }
        else
        {
            result.Results.ShouldNotContain(u => u.SubjectId == bobId, message);
        }
    }

    [Fact]
    public async Task Can_query_list_of_complex_attribute_by_eq_on_sub_property()
    {
        var emailsAttr = AttributeCode.Create("emails2");
        var emailType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("type")] = ComplexAttributeProperty.Of(ScalarDataType.String),
            [AttributeCode.Create("primary")] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        await AddDefinitionAsync(
            new AttributeDefinition
            {
                Code = emailsAttr,
                AttributeType = new ListAttributeType(emailType),
                Description = AttributeDescription.Create("Email addresses 2")
            }, _ct);

        var schema = await _admin.GetSchemaAsync(_ct);
        var attrs1 = new AttributeValueCollection(schema);
        attrs1.Set(emailsAttr,
            (IReadOnlyList<object>)new List<object>
            {
                new Dictionary<string, object> { ["value"] = "specific@example.com", ["type"] = "work", ["primary"] = true }
            });
        var targetId = UserSubjectId.New();
        (await _admin.CreateAsync(targetId, attrs1, _ct)).IsSuccess.ShouldBeTrue();

        var attrs2 = new AttributeValueCollection(schema);
        attrs2.Set(emailsAttr,
            (IReadOnlyList<object>)new List<object>
            {
                new Dictionary<string, object> { ["value"] = "other@example.com", ["type"] = "home", ["primary"] = false }
            });
        (await _admin.CreateAsync(UserSubjectId.New(), attrs2, _ct)).IsSuccess.ShouldBeTrue();

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("emails2.value eq \"specific@example.com\"");

        var result = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);

        result.Results.ShouldContain(u => u.SubjectId == targetId);
        result.Results.ShouldAllBe(u => u.SubjectId == targetId);
    }

    [Fact]
    public async Task Reads_return_the_schema_spelling_after_a_casing_only_schema_change()
    {
        await AddCasingTestDefinitionsAsync("nickname", "street", "value", _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("nickname"), "ally");
        attributes.Set(AttributeCode.Create("address"),
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["street"] = "Main" });
        attributes.Set(AttributeCode.Create("contacts"),
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["value"] = "office" } });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue("adding the profile is a precondition");
        await AddCasingTestDefinitionsAsync("nickName", "Street", "Value", _ct);

        var user = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();

        var values = user.Attributes.Values.ToDictionary(v => v.Code.Value, v => v.UntypedValue, StringComparer.Ordinal);
        values.Keys.ShouldBe(["nickName", "address", "contacts"], ignoreOrder: true);
        values["nickName"].ShouldBe("ally");
        var address = values["address"].ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        address.Keys.ShouldBe(["Street"]);
        address["Street"].ShouldBe("Main");
        var contact = values["contacts"].ShouldBeAssignableTo<IReadOnlyList<object>>().ShouldNotBeNull()
            .ShouldHaveSingleItem().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        contact.Keys.ShouldBe(["Value"]);
        contact["Value"].ShouldBe("office");
    }

    [Fact]
    public async Task Profile_read_after_a_casing_only_schema_change_can_be_saved_again()
    {
        await AddCasingTestDefinitionsAsync("nickname", "street", "value", _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("nickname"), "ally");
        attributes.Set(AttributeCode.Create("address"),
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["street"] = "Main" });
        attributes.Set(AttributeCode.Create("contacts"),
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["value"] = "office" } });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue("adding the profile is a precondition");
        await AddCasingTestDefinitionsAsync("nickName", "Street", "Value", _ct);
        var selfService = _serviceProvider.GetRequiredService<IUserProfileSelfService>();
        var update = (await selfService.TryGetAsync(subjectId, _ct)).ShouldNotBeNull().ToUpdate();
        update.Set(AttributeCode.Create("nickName"), "al");

        var updated = await selfService.TryUpdateAsync(subjectId, update.Validate(), _ct);

        updated.ShouldNotBeNull().Attributes[AttributeCode.Create("nickName")].UntypedValue.ShouldBe("al");
    }

    [Fact]
    public async Task Unique_value_is_found_and_enforced_after_a_casing_only_schema_change()
    {
        await AddCasingTestDefinitionsAsync("nickname", "street", "value", _ct);
        var attributes = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        attributes.Set(AttributeCode.Create("nickname"), "ally");
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue("adding the profile is a precondition");
        await AddCasingTestDefinitionsAsync("nickName", "street", "value", _ct);
        var duplicate = new AttributeValueCollection(await _admin.GetSchemaAsync(_ct));
        duplicate.Set(AttributeCode.Create("nickName"), "ally");

        var found = await _admin.GetByAttributeAsync(AttributeCode.Create("nickName"), "ally", _ct);
        var added = await _admin.CreateAsync(UserSubjectId.New(), duplicate, _ct);

        found.Item.ShouldNotBeNull().SubjectId.ShouldBe(subjectId);
        added.Errors.ShouldNotBeNull().ShouldContain(e => e.Code == StorageErrorCodes.DuplicateValue);
    }

    [Theory]
    [InlineData("top-level code", "NICKNAME", "nickname")]
    [InlineData("complex property", "Street", "street")]
    [InlineData("list entry property", "VALUE", "value")]
    [InlineData("padded complex property", " street ", "street")]
    public async Task Cannot_add_user_with_a_name_spelled_differently_from_the_schema(string scenario, string written, string defined)
    {
        await AddCasingTestDefinitionsAsync("nickname", "street", "value", _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        switch (scenario)
        {
            case "top-level code":
                attributes.Set(AttributeCode.Create(written), "ally");
                break;
            case "list entry property":
                attributes.Set(AttributeCode.Create("contacts"),
                    (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { [written] = "office" } });
                break;
            default:
                attributes.Set(AttributeCode.Create("address"),
                    (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { [written] = "Main" });
                break;
        }

        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, _ct);

        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Code.ShouldBe(StorageErrorCodes.ValidationFailed);
        error.Message.ShouldContain($"'{written}'");
        error.Message.ShouldContain($"'{defined}'");
        (await _admin.GetAsync(subjectId, _ct)).Found.ShouldBeFalse();
    }

    [Theory]
    [InlineData("VALUE")]
    [InlineData(" value ")]
    public async Task Cannot_add_user_with_a_nested_property_name_spelled_differently_from_the_schema(string written)
    {
        const string defined = "value";
        await AddDefinitionAsync(new AttributeDefinition
        {
            Code = AttributeCode.Create("contact"),
            AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
            {
                [AttributeCode.Create("address")] = ComplexAttributeProperty.Of(
                    new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                    {
                        [AttributeCode.Create(defined)] = ComplexAttributeProperty.Of(ScalarDataType.String)
                    }))
            })
        }, _ct);
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("contact"),
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                ["address"] = (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { [written] = "office" }
            });

        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, _ct);

        var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem("a misspelt nested property name is refused with one error");
        error.Code.ShouldBe(StorageErrorCodes.ValidationFailed, "a misspelt name is a validation failure");
        error.Message.ShouldContain($"'{written}'", customMessage: "the error names the spelling the caller wrote for the nested property");
        error.Message.ShouldContain($"'{defined}'", customMessage: "the error names the schema's spelling of the nested property");
        (await _admin.GetAsync(subjectId, _ct)).Found.ShouldBeFalse("a profile with a misspelt nested property name is not stored");
    }

    private async Task AddCasingTestDefinitionsAsync(string nickname, string street, string value, Ct ct)
    {
        AttributeDefinition[] definitions =
        [
            new()
            {
                Code = AttributeCode.Create(nickname),
                AttributeType = new ScalarAttributeType(ScalarDataType.String),
                IsUnique = true
            },
            new()
            {
                Code = AttributeCode.Create("address"),
                AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create(street)] = ComplexAttributeProperty.Of(ScalarDataType.String)
                })
            },
            new()
            {
                Code = AttributeCode.Create("contacts"),
                AttributeType = new ListAttributeType(new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create(value)] = ComplexAttributeProperty.Of(ScalarDataType.String)
                }))
            }
        ];
        var getResult = await _schemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        foreach (var definition in definitions)
        {
            if (schema.AttributeDefinitions.SingleOrDefault(d => d.Code == definition.Code) is { } existing)
            {
                _ = schema.AttributeDefinitions.Remove(existing);
            }

            schema.AttributeDefinitions.Add(definition);
        }

        var saveResult = getResult.Found
            ? await _schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await _schemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    private async Task AddNonUniqueSchema(Ct ct)
    {
        var definition = new AttributeDefinition
        {
            Code = AttributeCode.Create("name"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("User name attribute")
        };
        await AddDefinitionAsync(definition, ct);
    }

    private async Task AddDefinitionAsync(AttributeDefinition definition, Ct ct)
    {
        var getResult = await _schemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(definition);
        var saveResult = getResult.Found
            ? await _schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await _schemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    private async Task<UserSubjectId> AddUserWithName(string name, Ct ct)
    {
        var schema = await _admin.GetSchemaAsync(ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("name"), name);
        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, ct);
        result.IsSuccess.ShouldBeTrue();
        return subjectId;
    }
}
