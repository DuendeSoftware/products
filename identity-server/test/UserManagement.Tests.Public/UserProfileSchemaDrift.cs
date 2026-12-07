// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.Platform.UserManagement;

public sealed class UserProfileSchemaDrift : IAsyncLifetime
{
    private const string StoredNickname = "stored-nickname-text";
    private const string StoredNote = "stored-note-text";
    private const string StoredTag = "stored-tag-text";

    private static readonly AttributeCode Nickname = AttributeCode.Create("nickname");
    private static readonly AttributeCode Contact = AttributeCode.Create("contact");
    private static readonly AttributeCode Tags = AttributeCode.Create("tags");

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeLogCollector _logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
    private ServiceProvider _serviceProvider = null!;
    private IUserProfileAdmin _admin = null!;
    private ISchemaAdmin _schemaAdmin = null!;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync(
            services => services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(_logs))),
            _ => { });
        _admin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    [Fact]
    public async Task Reading_a_profile_whose_stored_values_no_longer_fit_the_schema_leaves_them_out_and_logs_a_warning_without_the_values()
    {
        await SetSchemaAsync(
            new AttributeDefinition { Code = Nickname, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition
            {
                Code = Contact,
                AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create("note")] = ComplexAttributeProperty.Of(ScalarDataType.String)
                })
            },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) });
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(Nickname, StoredNickname);
        attributes.Set(Contact, (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["note"] = StoredNote });
        attributes.Set(Tags, (IReadOnlyList<object>)new List<object> { "7", StoredTag });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        await SetSchemaAsync(
            new AttributeDefinition { Code = Nickname, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition
            {
                Code = Contact,
                AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create("note")] = ComplexAttributeProperty.Of(ScalarDataType.Integer)
                })
            },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.Integer)) });
        _logs.Clear();

        var profile = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();

        profile.Attributes.Values.ShouldNotContain(a => a.Code == Nickname);
        profile.Attributes[Contact].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()
            .ShouldNotBeNull().ShouldBeEmpty();
        profile.Attributes[Tags].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>()
            .ShouldNotBeNull().ShouldBe([7]);

        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        var warning = warnings.Single();
        warning.Message.ShouldContain("nickname");
        warning.Message.ShouldContain("contact.note");
        warning.Message.ShouldContain("tags[1]");
        warning.Message.ShouldContain(subjectId.Value);
        warning.Message.ShouldContain("user-profile");
        _logs.GetSnapshot().ShouldAllBe(r =>
            !r.Message.Contains(StoredNickname) && !r.Message.Contains(StoredNote) && !r.Message.Contains(StoredTag));
    }

    [Fact]
    public async Task An_attribute_removed_from_the_schema_is_left_out_on_read_and_logged_by_its_own_code()
    {
        var removed = AttributeCode.Create("removed_attribute");
        await SetSchemaAsync(
            new AttributeDefinition { Code = Nickname, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = removed, AttributeType = new ScalarAttributeType(ScalarDataType.String) });
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(Nickname, StoredNickname);
        attributes.Set(removed, StoredNote);
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        await SetSchemaAsync(new AttributeDefinition { Code = Nickname, AttributeType = new ScalarAttributeType(ScalarDataType.String) });
        _logs.Clear();

        var profile = (await _admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();

        profile.Attributes[Nickname].UntypedValue.ShouldBe(StoredNickname);
        profile.Attributes.Values.ShouldNotContain(a => a.Code == removed);
        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(1);
        warnings.Single().Message.ShouldContain(removed.Value);
        _logs.GetSnapshot().ShouldAllBe(r => !r.Message.Contains(StoredNote));
    }

    [Fact]
    public async Task A_nested_property_removed_from_the_schema_is_left_out_on_read_and_logged_so_the_profile_saves_unchanged()
    {
        ComplexAttributeType ContactType(params string[] properties) =>
            new(properties.ToDictionary(p => AttributeCode.Create(p), _ => ComplexAttributeProperty.Of(ScalarDataType.String)));
        await SetSchemaAsync(
            new AttributeDefinition { Code = Contact, AttributeType = ContactType("note", "removed_property", "removed_other") },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(ContactType("note", "removed_property", "removed_other")) });
        var schema = await _admin.GetSchemaAsync(_ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(Contact, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["note"] = "kept", ["removed_property"] = StoredNote, ["removed_other"] = StoredNote
        });
        attributes.Set(Tags, (IReadOnlyList<object>)new List<object>
        {
            new Dictionary<string, object> { ["note"] = "kept", ["removed_property"] = StoredTag }
        });
        var subjectId = UserSubjectId.New();
        (await _admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();
        await SetSchemaAsync(
            new AttributeDefinition { Code = Contact, AttributeType = ContactType("note") },
            new AttributeDefinition { Code = Tags, AttributeType = new ListAttributeType(ContactType("note")) });
        _logs.Clear();

        var stored = await _admin.GetAsync(subjectId, _ct);
        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        var update = await _admin.UpdateAsync(subjectId, stored.Item.ShouldNotBeNull().ToUpdate(), stored.Version!.Value, _ct);

        update.Errors.ShouldBeNull();
        update.IsSuccess.ShouldBeTrue();
        stored.Item.Attributes[Contact].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>()
            .ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>("note", "kept"));
        warnings.Count.ShouldBe(1);
        var warning = warnings.Single();
        warning.Message.ShouldContain("contact.removed_property");
        warning.Message.ShouldContain("contact.removed_other");
        warning.Message.ShouldContain("tags[0].removed_property");
        _logs.GetSnapshot().ShouldAllBe(r =>
            !r.Message.Contains(StoredNote) && !r.Message.Contains(StoredTag));
    }

    private async Task SetSchemaAsync(params AttributeDefinition[] definitions)
    {
        var getResult = await _schemaAdmin.GetAsync(SchemaId.UserProfile, _ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Clear();
        foreach (var definition in definitions)
        {
            schema.AttributeDefinitions.Add(definition);
        }

        var saveResult = getResult.Found
            ? await _schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, _ct)
            : await _schemaAdmin.CreateAsync(schema, _ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }
}
