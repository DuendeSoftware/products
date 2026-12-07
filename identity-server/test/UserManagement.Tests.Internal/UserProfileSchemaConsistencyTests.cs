// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.IdentityServer.Models;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.UserManagement;
using Duende.UserManagement.Import;
using Duende.UserManagement.Internal.Services;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Duende.UserManagement.Scim.Internal;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Duende.UserManagement.Scim.Internal.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using DataRange = Duende.Storage.Internal.Pagination.DataRange;
using Profile = Duende.UserManagement.Profiles.Internal.UserProfile;
using ProfileSubjectKey = Duende.UserManagement.Profiles.Internal.Storage.UserSubjectIdDskV1;
using StoreQuery = Duende.Storage.Internal.Querying.Query;
using ModelsDataRange = Duende.IdentityServer.Models.DataRange;

namespace Duende.Platform.UserManagement;

public sealed class UserProfileSchemaConsistencyTests : IAsyncLifetime
{
    private static readonly AttributeCode UserName = AttributeCode.Create("username");
    private static readonly AttributeCode Department = AttributeCode.Create("department");
    private static readonly AttributeCode Retained = AttributeCode.Create("retained");
    private static readonly AttributeCode Contact = AttributeCode.Create("contact");
    private static readonly AttributeCode Contacts = AttributeCode.Create("contacts");
    private static readonly AttributeCode ActiveCode = AttributeCode.Create("active");

    private readonly IReadOnlyAttributeSchema _schema = AttributeSchemaFactory.Create(
        [Definition(UserName, true), Definition(Department, false)]);
    private readonly IReadOnlyAttributeSchema _nextSchema = AttributeSchemaFactory.Create(
        [Definition(UserName, false), Definition(Department, true)]);
    private readonly SwitchingSchemaStore _schemaStore = new();
    private readonly OverwriteConflictResolver _conflictResolver = new();
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeLogCollector _logs = FakeLogCollector.Create(new FakeLogCollectorOptions());
    private ServiceProvider _services = null!;
    private UserProfileRepository _repository = null!;
    private IPartitionedStorageFactory _partitionedStorageFactory = null!;

    public async ValueTask InitializeAsync()
    {
        _schemaStore.Use(_schema);
        _services = await UsersServiceProviderFactory.CreateUsersBuilderAsync(null, false, services =>
        {
            _ = services.AddSingleton<ISchemaStore>(_schemaStore);
            _ = services.AddLogging(logging => logging.AddProvider(new FakeLoggerProvider(_logs)));
            _ = services.AddSingleton<IUserImportConflictResolver>(_conflictResolver);
            _ = services.AddSingleton<IServerUrls>(new TestServerUrls());
            _ = services.AddScoped<ScimUserCommandProcessor>();
        }, builder => builder.EnableScim(_ => { }, _ => { }));
        _repository = _services.GetRequiredService<UserProfileRepository>();
        _partitionedStorageFactory = _services.GetRequiredService<IPartitionedStorageFactory>();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task unique_non_case_exact_attribute_rejects_value_differing_only_by_case()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Insensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();

        var first = new AttributeValueCollection(schema);
        first.Set(UserName, "alice");
        (await admin.CreateAsync(UserSubjectId.New(), first, _ct)).IsSuccess.ShouldBeTrue();

        var second = new AttributeValueCollection(schema);
        second.Set(UserName, "Alice");
        (await admin.CreateAsync(UserSubjectId.New(), second, _ct)).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task unique_case_exact_attribute_allows_values_differing_only_by_case()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Sensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();

        var first = new AttributeValueCollection(schema);
        first.Set(UserName, "alice");
        (await admin.CreateAsync(UserSubjectId.New(), first, _ct)).IsSuccess.ShouldBeTrue();

        var second = new AttributeValueCollection(schema);
        second.Set(UserName, "Alice");
        (await admin.CreateAsync(UserSubjectId.New(), second, _ct)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task lookup_by_value_for_non_case_exact_attribute_ignores_case()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Insensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(UserName, "alice");
        var subjectId = UserSubjectId.New();
        (await admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        var result = await _repository.TryReadAsync(UserName, "ALICE", _ct);

        result.ShouldNotBeNull();
        result.Value.UserProfile.SubjectId.ShouldBe(subjectId);
    }

    [Fact]
    public async Task lookup_by_value_for_case_exact_attribute_requires_exact_casing()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Sensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(UserName, "alice");
        var subjectId = UserSubjectId.New();
        (await admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        var differentCasing = await _repository.TryReadAsync(UserName, "ALICE", _ct);
        var exactCasing = await _repository.TryReadAsync(UserName, "alice", _ct);

        differentCasing.ShouldBeNull();
        exactCasing.ShouldNotBeNull();
        exactCasing.Value.UserProfile.SubjectId.ShouldBe(subjectId);
    }

    [Fact]
    public async Task resaving_v1_users_upgrades_to_v2_keys_and_detects_case_collisions_for_insensitive_attribute()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Insensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var selfService = _services.GetRequiredService<IUserProfileSelfService>();

        // Seeded exactly as main stored them: a V1 key holds the value as written, so "alice" and
        // "Alice" coexist even though the schema is case-insensitive -- that collision is only
        // detected once the records are re-saved and their keys move to V2.
        var alice = await SeedLegacyUserAsync(schema, "alice", _ct);
        var aliceCased = await SeedLegacyUserAsync(schema, "Alice", _ct);
        var carol = await SeedLegacyUserAsync(schema, "carol", _ct);

        // Page through all users with the public admin/query API, as the upgrade guide instructs,
        // with a small page size so the 3 seeded users span more than one page.
        var subjectIds = await CollectAllSubjectIdsAsync(admin, _ct);
        subjectIds.Count.ShouldBe(3);

        // Read and re-save each user through the public self-service update API, as the upgrade
        // guide instructs. That API collapses "not found" and "conflict" into a null result, so a
        // null outcome here (after a successful read) means the re-save hit the uniqueness conflict.
        var outcomes = new Dictionary<UserSubjectId, UserProfile?>();
        foreach (var subjectId in subjectIds)
        {
            var profile = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
            outcomes[subjectId] = await selfService.TryUpdateAsync(subjectId, profile.ToUpdate().Validate(), _ct);
        }

        outcomes[carol].ShouldNotBeNull();
        var collisionOutcomes = new[] { outcomes[alice], outcomes[aliceCased] };
        collisionOutcomes.Count(outcome => outcome is not null).ShouldBe(1);
        collisionOutcomes.Count(outcome => outcome is null).ShouldBe(1);
        var survivor = outcomes[alice] is not null ? alice : aliceCased;

        // The non-colliding user is found by lookup-by-value with any casing.
        (await admin.GetByAttributeAsync(UserName, "carol", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(carol);
        (await admin.GetByAttributeAsync(UserName, "CAROL", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(carol);

        // The surviving half of the colliding pair is found by lookup-by-value with any casing too.
        (await admin.GetByAttributeAsync(UserName, "alice", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(survivor);
        (await admin.GetByAttributeAsync(UserName, "ALICE", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(survivor);
    }

    [Fact]
    public async Task resaving_v1_users_upgrades_to_v2_keys_without_collisions_for_sensitive_attribute()
    {
        var schema = AttributeSchemaFactory.Create([Definition(UserName, true, casing: AttributeCasing.Sensitive)]);
        _schemaStore.Use(schema);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var selfService = _services.GetRequiredService<IUserProfileSelfService>();

        var alice = await SeedLegacyUserAsync(schema, "alice", _ct);
        var aliceCased = await SeedLegacyUserAsync(schema, "Alice", _ct);
        var carol = await SeedLegacyUserAsync(schema, "carol", _ct);

        // Page through all users with the public admin/query API, as the upgrade guide instructs,
        // with a small page size so the 3 seeded users span more than one page.
        var subjectIds = await CollectAllSubjectIdsAsync(admin, _ct);
        subjectIds.Count.ShouldBe(3);

        // Read and re-save each user through the public self-service update API, as the upgrade
        // guide instructs.
        foreach (var subjectId in subjectIds)
        {
            var profile = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
            (await selfService.TryUpdateAsync(subjectId, profile.ToUpdate().Validate(), _ct)).ShouldNotBeNull();
        }

        (await admin.GetByAttributeAsync(UserName, "alice", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(alice);
        (await admin.GetByAttributeAsync(UserName, "Alice", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(aliceCased);
        (await admin.GetByAttributeAsync(UserName, "carol", _ct)).Item.ShouldNotBeNull().SubjectId.ShouldBe(carol);
        (await admin.GetByAttributeAsync(UserName, "ALICE", _ct)).Item.ShouldBeNull();
    }

    /// <summary>
    /// Pages through every user with the public admin query API, following the continuation token
    /// until no more pages remain, using a small page size so the 3 seeded users span multiple pages.
    /// </summary>
    private static async Task<List<UserSubjectId>> CollectAllSubjectIdsAsync(IUserProfileAdmin admin, Ct ct)
    {
        var subjectIds = new List<UserSubjectId>();
        var range = ModelsDataRange.FromContinuationToken(token: null, size: 2);

        do
        {
            var page = await admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Attribute(UserName), Range = range! }, ct);
            subjectIds.AddRange(page.Results.Select(profile => profile.SubjectId));

            range = page.HasNextResults && page.ResultsToken is { } nextToken
                ? ModelsDataRange.FromContinuationToken(nextToken, 2)
                : null;
        }
        while (range is not null);

        return subjectIds;
    }

    /// <summary>
    /// Writes a <see cref="UserProfileDso.V1"/> directly through partitioned storage with a subject key and an
    /// <see cref="AttributeValueDskV1"/> key for the unique "username" attribute, the way main stored it before
    /// <see cref="AttributeValueDskV2"/> existed: the value is stored exactly as written, with no case folding.
    /// </summary>
    private async Task<UserSubjectId> SeedLegacyUserAsync(IReadOnlyAttributeSchema schema, string username, Ct ct)
    {
        var subjectId = UserSubjectId.New();
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(UserName, username);
        var profile = new Profile(subjectId, schema, attributes.Validate());
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value, EavMapper.ToDsoList(schema, profile.Attributes.Values));
        var keys = new List<DataStorageKey>
        {
            DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)),
            DataStorageKey.Create(AttributeValueDskV1.Create(UserName, username))
        };
        var searchFields = new SearchFieldsBuilder().Add(new StringField(UserName.Value), username).Build();
        var createOp = CreateOperation.For(profile.Id.Uuid, dso, keys, searchFields, Expiration.NoExpiration);

        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], ct)).Success.ShouldBeTrue();

        return subjectId;
    }

    [Fact]
    public async Task stored_names_that_differ_from_the_schema_are_read_in_schema_spelling_and_the_first_duplicate_wins()
    {
        var schema = ComplexSchema(isQueryable: false);
        _schemaStore.Use(schema);
        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, schema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1("CONTACT", new Dictionary<string, object> { [" value "] = "first", ["VALUE"] = "second" }),
            new AttributeValueDso.V1("contacts", new List<object> { new Dictionary<string, object> { ["VALUE"] = "first", ["value"] = "second" } })
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();
        var selfService = _services.GetRequiredService<IUserProfileSelfService>();
        var stored = (await selfService.TryGetAsync(subjectId, _ct)).ShouldNotBeNull();

        var saved = (await selfService.TryUpdateAsync(subjectId, stored.ToUpdate().Validate(), _ct)).ShouldNotBeNull();

        foreach (var read in new[] { stored, saved, (await selfService.TryGetAsync(subjectId, _ct)).ShouldNotBeNull() })
        {
            var contact = read.Attributes.Values.Single(a => a.Code.Value == Contact.Value)
                .UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
            contact.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>("value", "first"));
            var entry = read.Attributes[Contacts].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>().ShouldNotBeNull()
                .ShouldHaveSingleItem().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
            entry.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>("value", "first"));
        }

        var record = await partitionedStorage.TryReadAsync(UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        record.Found.ShouldBeTrue();
        var storedAttributes = UserProfileDso.ToCurrent(record.Dso!).Attributes
            .ToDictionary(a => a.Name, a => JsonSerializer.SerializeToElement(a.Value));
        storedAttributes.Keys.ShouldBe(["contact", "contacts"], ignoreOrder: true);
        foreach (var value in new[] { storedAttributes["contact"], storedAttributes["contacts"].EnumerateArray().ShouldHaveSingleItem() })
        {
            var property = value.EnumerateObject().ShouldHaveSingleItem();
            property.Name.ShouldBe("value");
            property.Value.GetString().ShouldBe("first");
        }
    }

    [Fact]
    public async Task duplicate_top_level_stored_codes_are_read_as_a_single_value_on_every_path_and_an_unchanged_save_succeeds()
    {
        // Before the first-entry-wins rule applied at the top level, GetAsync's ToDictionary threw
        // (duplicate key) while the query path silently kept the first entry, so the two paths
        // disagreed and GetAsync returned a 500 instead of the same single value.
        var schema = ComplexSchema(isQueryable: false);
        _schemaStore.Use(schema);
        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, schema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1(UserName.Value, "first"),
            new AttributeValueDso.V1("USERNAME", "second")
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var reader = _services.GetRequiredService<UserProfileReader>();
        _logs.Clear();

        var read = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        var queried = (await reader.QueryAsync(null, null, Duende.Storage.Internal.Querying.SortDirection.Ascending, 1, 10, _ct))
            .Items.Single(r => r.SubjectId == subjectId);

        read.Attributes[UserName].UntypedValue.ShouldBe("first");
        queried.Attributes[UserName.Value].ShouldBe("first");

        // GetAsync and QueryAsync each convert the stored DSO independently, so each path logs its own
        // warning; both list the same path, in schema spelling.
        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(2);
        warnings.ShouldAllBe(w => w.Message.Contains(UserName.Value));

        var toUpdate = read.ToUpdate();
        var updateResult = await admin.UpdateAsync(subjectId, toUpdate, (Duende.IdentityServer.Models.DataVersion)1, _ct);
        updateResult.IsSuccess.ShouldBeTrue($"Update failed: {updateResult}");

        var record = await partitionedStorage.TryReadAsync(UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        record.Found.ShouldBeTrue();
        var storedAttributes = UserProfileDso.ToCurrent(record.Dso!).Attributes;
        storedAttributes.Count(a => string.Equals(a.Name, UserName.Value, StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }

    [Fact]
    public async Task direct_writes_and_import_reject_unindexable_complex_properties()
    {
        var schema = ComplexSchema(isQueryable: true);
        _schemaStore.Use(schema);
        var invalidValue = new Dictionary<string, object> { ["value"] = new string('x', 501) };
        var complex = new AttributeValueCollection(schema);
        complex.Set(Contact, (IReadOnlyDictionary<string, object>)invalidValue);
        var list = new AttributeValueCollection(schema);
        list.Set(Contacts, (IReadOnlyList<object>)new List<object> { invalidValue });
        var good = new AttributeValueCollection(schema);
        good.Set(UserName, "valid");

        var subjectId = UserSubjectId.New();
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var createResult = await admin.CreateAsync(subjectId, complex, _ct);

        createResult.IsSuccess.ShouldBeFalse();
        var createError = createResult.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        createError.Code.ShouldBe("validation_failed");
        createError.Message.ShouldContain("contact.value");
        (await admin.GetAsync(subjectId, _ct)).Found.ShouldBeFalse();

        var importedSubject = UserSubjectId.New();
        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [
                new UserImportRecord { SubjectId = importedSubject, ProfileAttributes = list.Validate() },
                new UserImportRecord { SubjectId = UserSubjectId.New(), ProfileAttributes = good.Validate() }
            ], _ct);

        result.Results[0].Status.ShouldBe(UserImportStatus.Failed);
        result.Results[0].Error.ShouldNotBeNull().ShouldContain("contacts.value");
        result.Results[1].Status.ShouldBe(UserImportStatus.Created);
        (await admin.GetAsync(importedSubject, _ct)).Found.ShouldBeFalse();
    }

    [Fact]
    public async Task normalized_complex_and_list_properties_are_queryable()
    {
        // Attribute writes must spell every name exactly as the schema does (reserved by
        // UserProfileRepository.ValidateNames), so the values below use canonical casing; this
        // test's focus is that the resulting dotted/bracket search-field paths are queryable.
        var schema = ComplexSchema(isQueryable: true);
        _schemaStore.Use(schema);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(Contact, (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["value"] = "office"
        });
        attributes.Set(Contacts, (IReadOnlyList<object>)new List<object>
        {
            new Dictionary<string, object> { ["value"] = "first" },
            new Dictionary<string, object> { ["value"] = "second" }
        });
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var subjectId = UserSubjectId.New();
        (await admin.CreateAsync(subjectId, attributes, _ct)).IsSuccess.ShouldBeTrue();

        foreach (var expression in new[] { "contact.value eq \"office\"", "contacts[value eq \"second\"]" })
        {
            var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create(expression);
            var result = await admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);
            result.Results.ShouldHaveSingleItem().SubjectId.ShouldBe(subjectId);
        }
    }

    [Fact]
    public async Task legacy_duplicate_complex_properties_are_read_with_the_first_value_and_can_be_saved_back()
    {
        // Before UserProfileReader.ToSchemaNames (added for #4926 on main) started collapsing
        // duplicate stored names to the first on read, this scenario required an explicit repair
        // step that threw ArgumentException until the caller fixed the duplicate. Reading now
        // resolves it silently (first value wins; stored_names_that_differ_from_the_schema_...
        // above covers the general case), so an update right after reading just succeeds.
        var oldSchema = ComplexSchema(isQueryable: false);
        var newSchema = ComplexSchema(isQueryable: true);
        var service = _services.GetRequiredService<IUserProfileSelfService>();
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);

        foreach (var (code, alias) in new[] { (Contact, "VALUE"), (Contacts, "VALUE"), (Contact, " value ") })
        {
            _schemaStore.Use(oldSchema);
            var duplicate = new Dictionary<string, object> { ["value"] = "first", [alias] = "second" };
            object storedValue = code == Contact
                ? duplicate
                : new List<object> { duplicate };

            var subjectId = UserSubjectId.New();
            var profile = new Profile(subjectId, oldSchema, ValidatedAttributeValueCollection.Empty);
            var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
            [
                new AttributeValueDso.V1(UserName.Value, "original"),
                new AttributeValueDso.V1(code.Value, storedValue)
            ]);
            var createOp = CreateOperation.For(profile.Id.Uuid, dso,
                [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
            (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();

            _schemaStore.Use(newSchema);
            var stored = (await service.TryGetAsync(subjectId, _ct)).ShouldNotBeNull();
            var value = code == Contact
                ? stored.Attributes[code].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull()
                : stored.Attributes[code].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>().ShouldNotBeNull()
                    .ShouldHaveSingleItem().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
            value.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>("value", "first"));

            var update = stored.ToUpdate();
            update.Set(UserName, "changed");

            var updated = (await service.TryUpdateAsync(subjectId, update.Validate(), _ct)).ShouldNotBeNull();

            updated.Attributes[UserName].UntypedValue.ShouldBe("changed");
        }
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("1e30")]
    public async Task stored_number_beyond_decimal_range_is_left_out_of_a_string_attribute_and_logged_on_every_read_path(string storedNumber)
    {
        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, _schema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
            [new AttributeValueDso.V1(Department.Value, JsonDocument.Parse(storedNumber).RootElement)]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var reader = _services.GetRequiredService<UserProfileReader>();
        _logs.Clear();

        var read = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        var queried = (await reader.QueryAsync(null, null, Duende.Storage.Internal.Querying.SortDirection.Ascending, 1, 10, _ct))
            .Items.Single(r => r.SubjectId == subjectId);

        read.Attributes.Values.ShouldBeEmpty();
        queried.Attributes.ShouldBeEmpty();
        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(2);
        warnings.ShouldAllBe(r => r.Message.Contains("department") && r.Message.Contains(subjectId.Value));
        _logs.GetSnapshot().ShouldAllBe(r => !r.Message.Contains(storedNumber));
    }

    [Fact]
    public async Task stored_entries_for_one_attribute_that_do_not_fit_are_logged_once_with_the_total_on_every_read_path()
    {
        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, _schema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1("Department", JsonDocument.Parse("1e400").RootElement),
            new AttributeValueDso.V1("department", JsonDocument.Parse("1e30").RootElement)
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var reader = _services.GetRequiredService<UserProfileReader>();
        _logs.Clear();

        _ = await admin.GetAsync(subjectId, _ct);
        _ = await reader.QueryAsync(null, null, Duende.Storage.Internal.Querying.SortDirection.Ascending, 1, 10, _ct);

        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.Count.ShouldBe(2, "one warning per read path");
        warnings.ShouldAllBe(r => r.Message.Contains("department"));
    }

    [Fact]
    public async Task concurrent_creates_for_a_subject_with_an_existing_user_record_report_already_exists_or_version_conflict()
    {
        // Simulates a subject whose user record already exists for another reason (e.g. it already has
        // an authenticator): the first create's user-record write is an UPDATE, not a CREATE, so two
        // concurrent creates can race on that shared record's version, not only on the profile's own key.
        var subjectId = UserSubjectId.New();
        var userRepository = _services.GetRequiredService<UserRepository>();
        (await userRepository.CreateAsync(subjectId, _ct)).ShouldBe(CreateResult.Success);
        var admin = _services.GetRequiredService<IUserProfileAdmin>();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            admin.CreateAsync(subjectId, new AttributeValueCollection(_schema), _ct)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        var losers = results.Where(r => !r.IsSuccess).ToList();
        losers.Count.ShouldBe(results.Length - 1);
        // The loser must be told the profile now exists (already_exists) rather than a bare
        // version_conflict on the shared user record, since the profile's own create did succeed.
        losers.ShouldAllBe(r => r.Errors.ShouldNotBeNull().Any(e => e.Code == "already_exists" || e.Code == "version_conflict"));
        losers.Any(r => r.Errors!.Any(e => e.Code == "already_exists")).ShouldBeTrue();
        (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("admin_create")]
    [InlineData("admin_update")]
    [InlineData("self_service_create")]
    [InlineData("self_service_update")]
    [InlineData("import")]
    [InlineData("import_merge")]
    [InlineData("scim_create")]
    [InlineData("scim_replace")]
    [InlineData("scim_patch")]
    public async Task writes_reject_a_schema_attribute_code_reserved_for_the_native_active_state(string operation)
    {
        // Simulates a schema stored before "active" became reserved (e.g. a preview build): injected
        // directly through the schema store, bypassing ISchemaAdmin/InMemorySchemaStore registration,
        // which would otherwise reject it up front.
        var reservedSchema = AttributeSchemaFactory.Create(
            [Definition(UserName, true), Definition(ActiveCode, false)]);
        var subjectId = UserSubjectId.New();

        if (operation is "admin_update" or "self_service_update" or "import_merge" or "scim_replace" or "scim_patch")
        {
            // Seeded while "active" wasn't part of the schema, so the write path under test is the
            // only place that can still reject it.
            _ = await SeedAsync(subjectId, _schema, Attributes(_schema, "before"));
        }

        _schemaStore.Use(reservedSchema);

        var attributes = new AttributeValueCollection(reservedSchema);
        attributes.Set(UserName, "after");
        attributes.Set(ActiveCode, "yes");

        switch (operation)
        {
            case "admin_create":
            {
                var result = await _services.GetRequiredService<IUserProfileAdmin>().CreateAsync(subjectId, attributes, _ct);
                result.IsSuccess.ShouldBeFalse();
                var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
                error.Code.ShouldBe("validation_failed");
                error.PropertyNames.ShouldNotBeNull().ShouldContain("Attributes");
                error.Message.ShouldContain(ActiveCode.Value);
                (await _repository.TryReadAsync(subjectId, _ct)).ShouldBeNull();
                break;
            }
            case "admin_update":
            {
                var result = await _services.GetRequiredService<IUserProfileAdmin>().UpdateAsync(subjectId, attributes, (Duende.IdentityServer.Models.DataVersion)1, _ct);
                result.IsSuccess.ShouldBeFalse();
                var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
                error.Code.ShouldBe("validation_failed");
                error.Message.ShouldContain(ActiveCode.Value);
                var unchanged = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
                unchanged.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
                break;
            }
            case "self_service_create":
            {
                var exception = await Should.ThrowAsync<ArgumentException>(async () =>
                    await _services.GetRequiredService<IUserProfileSelfService>().TryCreateAsync(subjectId, attributes.Validate(), _ct));
                exception.Message.ShouldContain(ActiveCode.Value);
                (await _repository.TryReadAsync(subjectId, _ct)).ShouldBeNull();
                break;
            }
            case "self_service_update":
            {
                var exception = await Should.ThrowAsync<ArgumentException>(async () =>
                    await _services.GetRequiredService<IUserProfileSelfService>().TryUpdateAsync(subjectId, attributes.Validate(), _ct));
                exception.Message.ShouldContain(ActiveCode.Value);
                var unchanged = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
                unchanged.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
                break;
            }
            case "import":
            {
                var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
                    [new UserImportRecord { SubjectId = subjectId, ProfileAttributes = attributes.Validate() }], _ct);
                result.Results.ShouldHaveSingleItem().Status.ShouldBe(UserImportStatus.Failed);
                result.Results[0].Error.ShouldNotBeNull().ShouldContain(ActiveCode.Value);
                (await _repository.TryReadAsync(subjectId, _ct)).ShouldBeNull();
                break;
            }
            case "import_merge":
            {
                _conflictResolver.TargetSubjectId = subjectId;
                var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
                    [new UserImportRecord { SubjectId = subjectId, ProfileAttributes = attributes.Validate() }], _ct);
                result.Results.ShouldHaveSingleItem().Status.ShouldBe(UserImportStatus.Failed);
                result.Results[0].Error.ShouldNotBeNull().ShouldContain(ActiveCode.Value);
                var unchanged = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
                unchanged.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
                break;
            }
            case "scim_create":
            {
                var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
                var result = await processor.CreateAsync(new ScimUserRequest
                {
                    Schemas = [ScimConstants.UserSchemaUrn],
                    UserName = "after",
                    AdditionalAttributes = new Dictionary<string, JsonElement> { [ActiveCode.Value] = JsonSerializer.SerializeToElement("yes") },
                }, _ct);
                result.StatusCode.ShouldBe(400);
                result.Detail.ShouldNotBeNull().ShouldContain(ActiveCode.Value);
                break;
            }
            case "scim_replace":
            {
                var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
                var result = await processor.ReplaceAsync(subjectId.Value, new ScimUserRequest
                {
                    Schemas = [ScimConstants.UserSchemaUrn],
                    UserName = "after",
                    AdditionalAttributes = new Dictionary<string, JsonElement> { [ActiveCode.Value] = JsonSerializer.SerializeToElement("yes") },
                }, null, _ct);
                result.StatusCode.ShouldBe(400);
                result.Detail.ShouldNotBeNull().ShouldContain(ActiveCode.Value);
                var unchanged = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
                unchanged.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
                break;
            }
            case "scim_patch":
            {
                var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
                var result = await processor.PatchAsync(subjectId.Value, new ScimPatchRequest
                {
                    Schemas = [ScimConstants.PatchOpSchemaUrn],
                    Operations = [new ScimPatchOperation { Op = "replace", Path = ActiveCode.Value, Value = JsonSerializer.SerializeToElement("yes") }]
                }, null, _ct);
                result.StatusCode.ShouldBe(400);
                result.Detail.ShouldNotBeNull().ShouldContain(ActiveCode.Value);
                var unchanged = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
                unchanged.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
                break;
            }
            default:
                throw new InvalidOperationException(operation);
        }
    }

    [Theory]
    [InlineData("create")]
    [InlineData("replace")]
    [InlineData("patch")]
    public async Task scim_writes_that_set_the_native_active_flag_do_not_hit_the_reserved_code_check(string operation)
    {
        // SCIM maps its "active" field to the profile's native IsActive flag (ScimUserCommandProcessor),
        // never to a schema attribute named "active", so these requests must keep working even though
        // "active" is reserved for extended attributes.
        var subjectId = UserSubjectId.New();
        if (operation is "replace" or "patch")
        {
            _ = await SeedAsync(subjectId, _schema, Attributes(_schema, "before"));
        }

        _schemaStore.Use(_schema);
        var processor = _services.GetRequiredService<ScimUserCommandProcessor>();

        var result = operation switch
        {
            "create" => await processor.CreateAsync(new ScimUserRequest
            {
                Schemas = [ScimConstants.UserSchemaUrn],
                UserName = "after",
                AdditionalAttributes = new Dictionary<string, JsonElement> { ["active"] = JsonSerializer.SerializeToElement(false) },
            }, _ct),
            "replace" => await processor.ReplaceAsync(subjectId.Value, new ScimUserRequest
            {
                Schemas = [ScimConstants.UserSchemaUrn],
                UserName = "after",
                AdditionalAttributes = new Dictionary<string, JsonElement> { ["active"] = JsonSerializer.SerializeToElement(false) },
            }, null, _ct),
            "patch" => await processor.PatchAsync(subjectId.Value, new ScimPatchRequest
            {
                Schemas = [ScimConstants.PatchOpSchemaUrn],
                Operations = [new ScimPatchOperation { Op = "replace", Path = "active", Value = JsonSerializer.SerializeToElement(false) }]
            }, null, _ct),
            _ => throw new InvalidOperationException(operation)
        };

        result.StatusCode.ShouldBe(operation == "create" ? 201 : 200, result.Detail);
        var resource = result.Value.ShouldBeOfType<ScimUserResource>();
        resource.AdditionalAttributes.ShouldNotBeNull()["active"].ShouldBe(false);
    }

    [Theory]
    [InlineData("admin_create")]
    [InlineData("admin_update")]
    [InlineData("self_service_create")]
    [InlineData("self_service_update")]
    public async Task service_rejects_values_validated_before_the_attribute_became_queryable(string operation)
    {
        var subjectId = UserSubjectId.New();
        if (operation == "self_service_update")
        {
            _ = await SeedAsync(subjectId, _nextSchema, Attributes(_nextSchema, "before"));
        }
        else if (operation == "admin_update")
        {
            // Seeded while "department" is not yet queryable, so a long value was fine at the time.
            _ = await SeedAsync(subjectId, _schema, Attributes(_schema, "before"));
        }

        var stale = new AttributeValueCollection(_schema);
        stale.Set(UserName, "after");
        stale.Set(Department, new string('x', 501));
        var validatedStale = stale.Validate();
        _schemaStore.Use(_nextSchema);

        if (operation == "admin_create")
        {
            var result = await _services.GetRequiredService<IUserProfileAdmin>().CreateAsync(subjectId, stale, _ct);

            result.IsSuccess.ShouldBeFalse();
            var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
            error.Code.ShouldBe("validation_failed");
            error.Message.ShouldContain(Department.Value);
            (await _repository.TryReadAsync(subjectId, _ct)).ShouldBeNull();
            return;
        }

        if (operation == "admin_update")
        {
            // "department" has since become queryable (schemaStore now returns _nextSchema). Reading
            // the profile first and validating against existingProfile.Schema (rather than a separately
            // fetched schema snapshot) means validation and persistence always agree, so the over-long
            // value is now caught as validation_failed instead of throwing ArgumentException deep in
            // the repository's search-field building.
            var result = await _services.GetRequiredService<IUserProfileAdmin>().UpdateAsync(subjectId, stale, (Duende.IdentityServer.Models.DataVersion)1, _ct);

            result.IsSuccess.ShouldBeFalse();
            var error = result.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
            error.Code.ShouldBe("validation_failed");
            error.Message.ShouldContain(Department.Value);
            var unchanged = await _repository.TryReadAsync(subjectId, _ct);
            unchanged.ShouldNotBeNull().UserProfile.Attributes[Department].UntypedValue.ShouldBe("before-department");
            return;
        }

        var exception = await Should.ThrowAsync<ArgumentException>(async () =>
        {
            _ = operation switch
            {
                "self_service_create" => await _services.GetRequiredService<IUserProfileSelfService>().TryCreateAsync(subjectId, validatedStale, _ct),
                "self_service_update" => await _services.GetRequiredService<IUserProfileSelfService>().TryUpdateAsync(subjectId, validatedStale, _ct),
                _ => throw new InvalidOperationException(operation)
            };
        });

        exception.ParamName.ShouldBe("attributes");
        exception.Message.ShouldContain(Department.Value);
        exception.Message.ShouldNotContain("(Parameter 'value')");
        var stored = await _repository.TryReadAsync(subjectId, _ct);
        if (operation == "self_service_update")
        {
            stored.ShouldNotBeNull().UserProfile.Attributes[Department].UntypedValue.ShouldBe("before-department");
        }
        else
        {
            stored.ShouldBeNull();
        }
    }

    [Fact]
    public async Task non_queryable_profile_strings_are_not_limited_by_search_index_rules()
    {
        _schemaStore.Use(_schema);
        var service = _services.GetRequiredService<IUserProfileSelfService>();
        var values = new[] { "", "a\0b", new string('x', 501) };
        for (var i = 0; i < values.Length; i++)
        {
            var attributes = new AttributeValueCollection(_schema);
            attributes.Set(UserName, $"user-{i}");
            attributes.Set(Department, values[i]);
            var subjectId = UserSubjectId.New();

            var created = await service.TryCreateAsync(subjectId, attributes.Validate(), _ct);

            created.ShouldNotBeNull();
            var stored = await service.TryGetAsync(subjectId, _ct);
            stored.ShouldNotBeNull().Attributes[Department].UntypedValue.ShouldBe(values[i]);
        }
    }

    [Fact]
    public async Task import_rejects_stale_unindexable_values_without_blocking_next_record()
    {
        var stale = new AttributeValueCollection(_schema);
        stale.Set(UserName, "bad");
        stale.Set(Department, new string('x', 501));
        var bad = UserSubjectId.New();
        var good = UserSubjectId.New();
        _schemaStore.Use(_nextSchema);

        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [
                new UserImportRecord { SubjectId = bad, ProfileAttributes = stale.Validate() },
                new UserImportRecord { SubjectId = good, ProfileAttributes = Attributes(_nextSchema, "good") }
            ], _ct);

        result.Results[0].Status.ShouldBe(UserImportStatus.Failed);
        result.Results[0].Error.ShouldNotBeNull().ShouldContain(Department.Value);
        result.Results[1].Status.ShouldBe(UserImportStatus.Created);
        (await _repository.TryReadAsync(bad, _ct)).ShouldBeNull();
    }

    [Fact]
    public async Task import_merge_rejects_retained_unindexable_value_without_changing_profile()
    {
        var subjectId = UserSubjectId.New();
        var old = new AttributeValueCollection(_schema);
        old.Set(UserName, "before");
        old.Set(Department, new string('x', 501));
        _ = await SeedAsync(subjectId, _schema, old.Validate());
        _conflictResolver.TargetSubjectId = subjectId;
        var incoming = new AttributeValueCollection(_nextSchema);
        incoming.Set(UserName, "after");
        _schemaStore.Use(_nextSchema);

        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [new UserImportRecord { SubjectId = subjectId, ProfileAttributes = incoming.Validate() }], _ct);

        result.Results.ShouldHaveSingleItem().Status.ShouldBe(UserImportStatus.Failed);
        result.Results[0].Error.ShouldNotBeNull().ShouldContain(Department.Value);
        var stored = (await _repository.TryReadAsync(subjectId, _ct)).ShouldNotBeNull();
        stored.UserProfile.Attributes[Department].UntypedValue.ShouldBe(new string('x', 501));
        stored.UserProfile.Attributes[UserName].UntypedValue.ShouldBe("before");
    }

    [Theory]
    [InlineData("admin_create")]
    [InlineData("self_service_create")]
    [InlineData("self_service_update")]
    public async Task service_writes_use_one_schema_read_for_keys_and_search_fields(string operation)
    {
        var subjectId = UserSubjectId.New();
        if (operation == "self_service_update")
        {
            _ = await SeedAsync(subjectId, _schema, Attributes(_schema, "before"));
        }
        _schemaStore.Use(_schema, _nextSchema);

        if (operation == "admin_create")
        {
            var plainAttributes = new AttributeValueCollection(_schema);
            plainAttributes.Set(UserName, "after");
            plainAttributes.Set(Department, "after-department");
            var createResult = await _services.GetRequiredService<IUserProfileAdmin>().CreateAsync(subjectId, plainAttributes, _ct);
            createResult.IsSuccess.ShouldBeTrue();
            createResult.Id.ShouldBe(subjectId);
        }
        else
        {
            var attributes = Attributes(_schema, "after");
            var profile = operation switch
            {
                "self_service_create" => await _services.GetRequiredService<IUserProfileSelfService>().TryCreateAsync(subjectId, attributes, _ct),
                "self_service_update" => await _services.GetRequiredService<IUserProfileSelfService>().TryUpdateAsync(subjectId, attributes, _ct),
                _ => throw new InvalidOperationException(operation)
            };
            profile.ShouldNotBeNull().SubjectId.ShouldBe(subjectId);
        }

        _schemaStore.ReadCount.ShouldBe(1);
        await AssertIndexesAsync(subjectId, "after");
        if (operation == "self_service_update")
        {
            await AssertAttributeIndexAsync(subjectId, UserName, "before", false);
        }
        _schemaStore.ReadCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("create_batch")]
    [InlineData("create_aspect")]
    [InlineData("update")]
    [InlineData("update_batch")]
    [InlineData("update_aspect")]
    public async Task repository_writes_index_the_profile_schema_without_reading_the_store(string operation)
    {
        var subjectId = UserSubjectId.New();
        var isUpdate = operation.StartsWith("update", StringComparison.Ordinal);
        var profile = isUpdate
            ? await SeedAsync(subjectId, _schema, Attributes(_schema, "before"))
            : new Profile(subjectId, _schema, Attributes(_schema, "after"));
        if (isUpdate)
        {
            profile.ReplaceAttributes(Attributes(_schema, "after"));
        }
        _schemaStore.Use(_nextSchema);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);

        switch (operation)
        {
            case "create":
                (await _repository.CreateAsync(profile, _ct)).ShouldBe(CreateResult.Success);
                break;
            case "create_batch":
                (await partitionedStorage.ExecuteBatchAsync(await _repository.CreateBatchOperationAsync(profile, _ct), [], _ct)).Success.ShouldBeTrue();
                break;
            case "create_aspect":
                var (create, aspectRef) = UserProfileRepository.CreateAspectBatchOperation(profile);
                aspectRef.Id.ShouldBe(profile.Id.Uuid.Value);
                (await partitionedStorage.ExecuteBatchAsync([create], [], _ct)).Success.ShouldBeTrue();
                break;
            case "update":
                (await _repository.UpdateAsync(profile, 1, _ct)).ShouldBe(UpdateResult.Success);
                break;
            case "update_batch":
                (await partitionedStorage.ExecuteBatchAsync(await _repository.UpdateBatchOperationAsync(profile, 1, _ct), [], _ct)).Success.ShouldBeTrue();
                break;
            case "update_aspect":
                (await partitionedStorage.ExecuteBatchAsync([UserProfileRepository.UpdateAspectOnlyBatchOperation(profile, 1)], [], _ct)).Success.ShouldBeTrue();
                break;
            default:
                throw new InvalidOperationException(operation);
        }

        _schemaStore.ReadCount.ShouldBe(0);
        await AssertIndexesAsync(subjectId, "after");
        if (isUpdate)
        {
            await AssertAttributeIndexAsync(subjectId, UserName, "before", false);
        }
        _schemaStore.ReadCount.ShouldBe(0);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("replace")]
    [InlineData("replace_profileless_root")]
    [InlineData("patch")]
    public async Task scim_writes_validate_and_index_using_the_single_loaded_schema(string operation)
    {
        var subjectId = UserSubjectId.New();
        if (operation is "replace" or "patch")
        {
            _ = await SeedAsync(subjectId, _schema, Attributes(_schema, "before"));
        }
        else if (operation == "replace_profileless_root")
        {
            (await _services.GetRequiredService<UserRepository>().CreateAsync(subjectId, _ct)).ShouldBe(CreateResult.Success);
        }
        _schemaStore.Use(_schema, _nextSchema);
        var processor = _services.GetRequiredService<ScimUserCommandProcessor>();
        var request = new ScimUserRequest
        {
            Schemas = [ScimConstants.UserSchemaUrn],
            UserName = "after",
            AdditionalAttributes = new Dictionary<string, JsonElement>
            {
                [Department.Value] = JsonSerializer.SerializeToElement("after-department")
            }
        };

        var result = operation switch
        {
            "create" => await processor.CreateAsync(request, _ct),
            "replace" or "replace_profileless_root" => await processor.ReplaceAsync(subjectId.Value, request, null, _ct),
            "patch" => await processor.PatchAsync(subjectId.Value, new ScimPatchRequest
            {
                Schemas = [ScimConstants.PatchOpSchemaUrn],
                Operations =
                [
                    new ScimPatchOperation { Op = "replace", Path = "userName", Value = JsonSerializer.SerializeToElement("after") },
                    new ScimPatchOperation { Op = "replace", Path = Department.Value, Value = JsonSerializer.SerializeToElement("after-department") }
                ]
            }, null, _ct),
            _ => throw new InvalidOperationException(operation)
        };

        result.StatusCode.ShouldBe(operation == "create" ? 201 : 200, result.Detail);
        var resource = result.Value.ShouldBeOfType<ScimUserResource>();
        resource.UserName.ShouldBe("after");
        if (operation == "create")
        {
            subjectId = UserSubjectId.Create(resource.Id);
        }
        resource.Id.ShouldBe(subjectId.Value);
        _schemaStore.ReadCount.ShouldBe(1);
        await AssertIndexesAsync(subjectId, "after");
        if (operation is "replace" or "patch")
        {
            await AssertAttributeIndexAsync(subjectId, UserName, "before", false);
        }
        _schemaStore.ReadCount.ShouldBe(1);
    }

    [Fact]
    public async Task import_creation_reuses_the_batch_schema_for_all_profile_indexes()
    {
        var first = UserSubjectId.New();
        var second = UserSubjectId.New();
        _schemaStore.Use(_schema, _nextSchema);

        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [
                new UserImportRecord { SubjectId = first, ProfileAttributes = Attributes(_schema, "first") },
                new UserImportRecord { SubjectId = second, ProfileAttributes = Attributes(_schema, "second") }
            ], _ct);

        result.Results.Select(item => item.Status).ShouldBe([UserImportStatus.Created, UserImportStatus.Created]);
        _schemaStore.ReadCount.ShouldBe(1);
        await AssertIndexesAsync(first, "first");
        await AssertIndexesAsync(second, "second");
        _schemaStore.ReadCount.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task import_merge_uses_the_profile_read_schema_instead_of_the_batch_schema_on_each_attempt(bool retry)
    {
        var profileSchema = AttributeSchemaFactory.Create(
        [
            .. _schema.AttributeDefinitions.Values,
            Definition(Retained, true) with { IsRequired = true }
        ]);
        var subjectId = UserSubjectId.New();
        var initial = new AttributeValueCollection(profileSchema, Attributes(_schema, "before"));
        initial.Set(Retained, "keep-me");
        var profile = await SeedAsync(subjectId, profileSchema, initial.Validate());
        _conflictResolver.TargetSubjectId = subjectId;

        if (retry)
        {
            _schemaStore.Use(_nextSchema, _nextSchema, profileSchema, _nextSchema);
            _schemaStore.BeforeRead = async count =>
            {
                if (count == 2)
                {
                    // Advance the persisted aspect after the first merge read, forcing its write to retry.
                    var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
                    var concurrentWrite = UserProfileRepository.UpdateAspectOnlyBatchOperation(profile, 1);
                    (await partitionedStorage.ExecuteBatchAsync([concurrentWrite], [], _ct)).Success.ShouldBeTrue();
                }
            };
        }
        else
        {
            _schemaStore.Use(_nextSchema, profileSchema, _nextSchema);
        }

        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [new UserImportRecord { SubjectId = subjectId, ProfileAttributes = Attributes(_schema, "after") }], _ct);

        result.Results.ShouldHaveSingleItem().Status.ShouldBe(UserImportStatus.Updated);
        _conflictResolver.CallCount.ShouldBe(1);
        _schemaStore.ReadCount.ShouldBe(retry ? 3 : 2);
        await AssertIndexesAsync(subjectId, "after");
        await AssertAttributeIndexAsync(subjectId, Retained, "keep-me", true);
        await AssertAttributeIndexAsync(subjectId, UserName, "before", false);
        var partitionedStorageAfter = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var persisted = await partitionedStorageAfter.TryReadAsync(
            UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        persisted.Version.ShouldBe(retry ? 3 : 2);
        var storedAttributes = EavMapper.ConvertStored(persisted.Dso.ShouldBeOfType<UserProfileDso.V2>().Attributes, profileSchema).Values;
        storedAttributes.Single(attribute => attribute.Code == Retained).UntypedValue.ShouldBe("keep-me");
        _schemaStore.ReadCount.ShouldBe(retry ? 3 : 2);
    }

    [Theory]
    [InlineData("removed", "Attribute 'retained' is not defined in the schema.")]
    [InlineData("type_changed", "Attribute 'retained' type mismatch: expected 'Integer'.")]
    [InlineData("required", "Required attribute 'required' is missing.")]
    public async Task import_merge_schema_mismatch_fails_only_that_record(string change, string expectedError)
    {
        var incomingSchema = AttributeSchemaFactory.Create([.. _schema.AttributeDefinitions.Values, Definition(Retained, false)]);
        var profileSchema = change switch
        {
            "removed" => _schema,
            "type_changed" => AttributeSchemaFactory.Create(
            [
                .. _schema.AttributeDefinitions.Values,
                Definition(Retained, false) with { AttributeType = new ScalarAttributeType(ScalarDataType.Integer) }
            ]),
            "required" => AttributeSchemaFactory.Create(
            [
                .. incomingSchema.AttributeDefinitions.Values,
                Definition(AttributeCode.Create("required"), false) with { IsRequired = true }
            ]),
            _ => throw new InvalidOperationException(change)
        };
        var subjectId = UserSubjectId.New();
        var nextSubjectId = UserSubjectId.New();
        var initial = Attributes(_schema, "before");
        _ = await SeedAsync(subjectId, _schema, initial);
        _conflictResolver.TargetSubjectId = subjectId;
        var incoming = new AttributeValueCollection(incomingSchema, Attributes(_schema, "after"));
        incoming.Set(Retained, "incoming");
        _schemaStore.Use(incomingSchema, profileSchema);

        var result = await _services.GetRequiredService<IUserImporter>().ImportAsync(
            [
                new UserImportRecord { SubjectId = subjectId, ProfileAttributes = incoming.Validate() },
                new UserImportRecord { SubjectId = nextSubjectId, ProfileAttributes = Attributes(incomingSchema, "next") }
            ], _ct);

        result.Results.Count.ShouldBe(2);
        result.Results[0].SubjectId.ShouldBe(subjectId);
        result.Results[0].Status.ShouldBe(UserImportStatus.Failed);
        result.Results[0].Error.ShouldBe(expectedError);
        result.Results[1].SubjectId.ShouldBe(nextSubjectId);
        result.Results[1].Status.ShouldBe(UserImportStatus.Created);
        result.Results[1].Error.ShouldBeNull();
        _schemaStore.ReadCount.ShouldBe(2);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var persisted = await partitionedStorage.TryReadAsync(
            UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        persisted.Version.ShouldBe(1);
        var storedAttributes = EavMapper.ConvertStored(persisted.Dso.ShouldBeOfType<UserProfileDso.V2>().Attributes, _schema).Values;
        storedAttributes.ShouldBe(initial, ignoreOrder: true);
        await AssertIndexesAsync(subjectId, "before");
        await AssertAttributeIndexAsync(subjectId, UserName, "after", false);
        await AssertIndexesAsync(nextSubjectId, "next");
    }

    [Fact]
    public async Task GetAsync_admin_query_scim_list_and_scim_search_agree_on_values_that_no_longer_match_the_schema()
    {
        var keep = AttributeCode.Create("keep");
        var intLeadingZero = AttributeCode.Create("int_leading_zero");
        var intFraction = AttributeCode.Create("int_fraction");
        var boolTopLevel = AttributeCode.Create("bool_top_level");
        var dateTopLevel = AttributeCode.Create("date_top_level");
        var dateTimeNoOffset = AttributeCode.Create("datetime_no_offset");
        var dictUnderScalar = AttributeCode.Create("dict_under_scalar");
        var complexAttr = AttributeCode.Create("complex_attr");
        var listAttr = AttributeCode.Create("list_attr");
        var contact = AttributeCode.Create("contact");
        var boolSub = AttributeCode.Create("bool_sub");
        var dateSub = AttributeCode.Create("date_sub");
        var keptSub = AttributeCode.Create("kept_sub");

        var contactType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [boolSub] = ComplexAttributeProperty.Of(ScalarDataType.Boolean),
            [dateSub] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [keptSub] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        var schema = AttributeSchemaFactory.Create(
        [
            new AttributeDefinition { Code = keep, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition { Code = intLeadingZero, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition { Code = intFraction, AttributeType = new ScalarAttributeType(ScalarDataType.Integer) },
            new AttributeDefinition { Code = boolTopLevel, AttributeType = new ScalarAttributeType(ScalarDataType.Boolean) },
            new AttributeDefinition { Code = dateTopLevel, AttributeType = new ScalarAttributeType(ScalarDataType.Date) },
            new AttributeDefinition { Code = dateTimeNoOffset, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime) },
            new AttributeDefinition { Code = dictUnderScalar, AttributeType = new ScalarAttributeType(ScalarDataType.String) },
            new AttributeDefinition
            {
                Code = complexAttr,
                AttributeType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
                {
                    [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
                })
            },
            new AttributeDefinition { Code = listAttr, AttributeType = new ListAttributeType(new ScalarAttributeType(ScalarDataType.String)) },
            new AttributeDefinition { Code = contact, AttributeType = contactType }
        ]);
        _schemaStore.Use(schema);

        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, schema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1(keep.Value, "kept-value"),
            new AttributeValueDso.V1(intLeadingZero.Value, "01"),
            new AttributeValueDso.V1(intFraction.Value, JsonDocument.Parse("1.5").RootElement),
            new AttributeValueDso.V1(boolTopLevel.Value, "True"),
            new AttributeValueDso.V1(dateTopLevel.Value, "05/06/2024"),
            new AttributeValueDso.V1(dateTimeNoOffset.Value, "2026-01-01T00:00:00"),
            new AttributeValueDso.V1(dictUnderScalar.Value, new Dictionary<string, object> { ["x"] = "y" }),
            new AttributeValueDso.V1(complexAttr.Value, "not-a-dictionary"),
            new AttributeValueDso.V1(listAttr.Value, new Dictionary<string, object> { ["a"] = "b" }),
            new AttributeValueDso.V1(contact.Value, new Dictionary<string, object>
            {
                [boolSub.Value] = "True",
                [dateSub.Value] = "05/06/2024",
                [keptSub.Value] = "kept-nested"
            })
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();

        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var getResult = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        var queryResult = (await admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Range = ModelsDataRange.FromPage(1, 50) }, _ct))
            .Results.Single(p => p.SubjectId == subjectId);

        var listEndpoint = _services.GetRequiredService<ScimListUsersEndpoint>();
        var searchEndpoint = _services.GetRequiredService<ScimSearchUsersEndpoint>();
        var httpContext = new DefaultHttpContext { RequestServices = _services };

        var listResult = await listEndpoint.HandleAsync(httpContext, null, 1, null, null, null, null, null, _ct);
        var listResponse = ((IValueHttpResult)listResult).Value.ShouldBeOfType<ScimListResponse<ScimUserResource>>();
        var listResource = listResponse.Resources.Single(r => r.Id == subjectId.Value);

        var searchResult = await searchEndpoint.HandleAsync(new ScimSearchRequest { StartIndex = 1 }, httpContext, _ct);
        var searchResponse = ((IValueHttpResult)searchResult).Value.ShouldBeOfType<ScimListResponse<ScimUserResource>>();
        var searchResource = searchResponse.Resources.Single(r => r.Id == subjectId.Value);

        // Values that comply only at top level (the User Management 1.0.0 legacy forms) are kept.
        getResult.Attributes[boolTopLevel].UntypedValue.ShouldBe(true);
        getResult.Attributes[dateTopLevel].UntypedValue.ShouldBe(new DateOnly(2024, 5, 6));
        var getContact = getResult.Attributes[contact].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        getContact.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>(keptSub.Value, "kept-nested"));

        // Everything that doesn't comply at any level is left out: a fraction or a leading zero under
        // Integer, a DateTime without an offset, a dictionary under a scalar, a scalar under Complex, a
        // dictionary under List, and the legacy Boolean/Date forms nested rather than top level.
        foreach (var skipped in new[] { intLeadingZero, intFraction, dateTimeNoOffset, dictUnderScalar, complexAttr, listAttr })
        {
            getResult.Attributes.Values.ShouldNotContain(a => a.Code == skipped);
        }

        bool HasAdditional(ScimUserResource resource, AttributeCode code) =>
            resource.AdditionalAttributes?.ContainsKey(code.Value) == true;

        foreach (var resource in new[] { listResource, searchResource })
        {
            resource.AdditionalAttributes.ShouldNotBeNull()[boolTopLevel.Value].ShouldBe(true);
            resource.AdditionalAttributes[dateTopLevel.Value].ShouldBe("2024-05-06");
            var scimContact = resource.AdditionalAttributes[contact.Value].ShouldBeAssignableTo<Dictionary<string, object?>>().ShouldNotBeNull();
            scimContact.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object?>(keptSub.Value, "kept-nested"));
            foreach (var skipped in new[] { intLeadingZero, intFraction, dateTimeNoOffset, dictUnderScalar, complexAttr, listAttr })
            {
                HasAdditional(resource, skipped).ShouldBeFalse();
            }
        }

        // The admin query path, built on the same reader, must report exactly what GetAsync does.
        queryResult.Attributes[boolTopLevel].UntypedValue.ShouldBe(true);
        queryResult.Attributes[dateTopLevel].UntypedValue.ShouldBe(new DateOnly(2024, 5, 6));
        var queryContact = queryResult.Attributes[contact].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        queryContact.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, object>(keptSub.Value, "kept-nested"));
        foreach (var skipped in new[] { intLeadingZero, intFraction, dateTimeNoOffset, dictUnderScalar, complexAttr, listAttr })
        {
            queryResult.Attributes.Values.ShouldNotContain(a => a.Code == skipped);
        }
    }

    [Fact]
    public async Task reading_a_profile_then_saving_it_unchanged_removes_skipped_complex_and_list_values_and_the_next_read_logs_nothing()
    {
        var intProp = AttributeCode.Create("int_prop");
        var dateProp = AttributeCode.Create("date_prop");
        var dateTimeProp = AttributeCode.Create("datetime_prop");
        var boolProp = AttributeCode.Create("bool_prop");
        var data = AttributeCode.Create("data");
        var items = AttributeCode.Create("items");

        var dataType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [intProp] = ComplexAttributeProperty.Of(ScalarDataType.Integer),
            [dateProp] = ComplexAttributeProperty.Of(ScalarDataType.Date),
            [dateTimeProp] = ComplexAttributeProperty.Of(ScalarDataType.DateTime),
            [boolProp] = ComplexAttributeProperty.Of(ScalarDataType.Boolean)
        });
        var schema = AttributeSchemaFactory.Create(
        [
            new AttributeDefinition { Code = data, AttributeType = dataType },
            new AttributeDefinition { Code = items, AttributeType = new ListAttributeType(dataType) }
        ]);
        _schemaStore.Use(schema);

        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, schema, ValidatedAttributeValueCollection.Empty);
        // "data" has a bad Integer and a bad DateTime, but good Date and Boolean; the list's one
        // element has a bad Date and a bad Boolean, but a good Integer and DateTime.
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1(data.Value, new Dictionary<string, object>
            {
                [intProp.Value] = "01",
                [dateProp.Value] = "2026-01-01",
                [dateTimeProp.Value] = "2026-01-01T00:00:00",
                [boolProp.Value] = true
            }),
            new AttributeValueDso.V1(items.Value, new List<object>
            {
                new Dictionary<string, object>
                {
                    [intProp.Value] = 7,
                    [dateProp.Value] = "01/01/2026",
                    [dateTimeProp.Value] = "2026-01-01T00:00:00+00:00",
                    [boolProp.Value] = "True"
                }
            })
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();

        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        _logs.Clear();
        var getResult = await admin.GetAsync(subjectId, _ct);
        var stored = getResult.Item.ShouldNotBeNull();
        var warnings = _logs.GetSnapshot().Where(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped").ToList();
        warnings.ShouldHaveSingleItem();

        var dataValue = stored.Attributes[data].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        dataValue.Keys.ShouldBe([dateProp.Value, boolProp.Value], ignoreOrder: true);
        var itemValue = stored.Attributes[items].UntypedValue.ShouldBeAssignableTo<IReadOnlyList<object>>().ShouldNotBeNull()
            .ShouldHaveSingleItem().ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull();
        itemValue.Keys.ShouldBe([intProp.Value, dateTimeProp.Value], ignoreOrder: true);

        var update = await admin.UpdateAsync(subjectId, stored.ToUpdate(), getResult.Version!.Value, _ct);
        update.IsSuccess.ShouldBeTrue(string.Join("; ", update.Errors ?? []));

        var record = await partitionedStorage.TryReadAsync(UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), _ct);
        var storedDso = UserProfileDso.ToCurrent(record.Dso!);
        var storedValues = EavMapper.ConvertStored(storedDso.Attributes, schema).Values;
        storedValues.Single(a => a.Code == data).UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull()
            .Keys.ShouldBe([dateProp.Value, boolProp.Value], ignoreOrder: true);

        _logs.Clear();
        var secondRead = (await admin.GetAsync(subjectId, _ct)).Item.ShouldNotBeNull();
        _logs.GetSnapshot().ShouldNotContain(r => r.Level == LogLevel.Warning && r.Id.Name == "StoredAttributeValuesSkipped");
        secondRead.Attributes[data].UntypedValue.ShouldBeAssignableTo<IReadOnlyDictionary<string, object>>().ShouldNotBeNull()
            .Keys.ShouldBe([dateProp.Value, boolProp.Value], ignoreOrder: true);
    }

    [Fact]
    public async Task an_unchanged_save_fails_when_the_only_stored_value_for_a_required_attribute_was_skipped_on_read()
    {
        var required = AttributeCode.Create("required_attribute");
        var otherSchema = AttributeSchemaFactory.Create(
            [Definition(UserName, false), Definition(required, false) with { IsRequired = true }]);
        _schemaStore.Use(otherSchema);
        var subjectId = UserSubjectId.New();
        var profile = new Profile(subjectId, otherSchema, ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value,
        [
            new AttributeValueDso.V1(UserName.Value, "kept-user"),
            new AttributeValueDso.V1(required.Value, JsonDocument.Parse("1e400").RootElement)
        ]);
        var createOp = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        (await partitionedStorage.ExecuteBatchAsync([createOp], [], _ct)).Success.ShouldBeTrue();

        // "required_attribute" is declared as String in otherSchema above but stored as a JSON number
        // beyond decimal range, which never complies with String (the Decimal text rule): it is
        // skipped on read, leaving the profile without a value for a required attribute.
        var admin = _services.GetRequiredService<IUserProfileAdmin>();
        var getResult = await admin.GetAsync(subjectId, _ct);
        var stored = getResult.Item.ShouldNotBeNull();
        stored.Attributes.Values.ShouldNotContain(a => a.Code == required);

        var update = await admin.UpdateAsync(subjectId, stored.ToUpdate(), getResult.Version!.Value, _ct);

        update.IsSuccess.ShouldBeFalse();
        var error = update.Errors.ShouldNotBeNull().ShouldHaveSingleItem();
        error.Message.ShouldContain($"Required attribute '{required.Value}' is missing");
    }

    private async Task<Profile> SeedAsync(UserSubjectId subjectId, IReadOnlyAttributeSchema schema, ValidatedAttributeValueCollection attributes)
    {
        var profile = new Profile(subjectId, schema, attributes);
        (await _repository.CreateAsync(profile, _ct)).ShouldBe(CreateResult.Success);
        return profile;
    }

    private async Task AssertIndexesAsync(UserSubjectId subjectId, string value)
    {
        await AssertAttributeIndexAsync(subjectId, UserName, value, true);
        await AssertAttributeIndexAsync(subjectId, Department, $"{value}-department", false);
    }

    private async Task AssertAttributeIndexAsync(UserSubjectId subjectId, AttributeCode code, string value, bool indexed)
    {
        // Query partitioned storage directly so verification cannot consume another schema from the sequence.
        var partitionedStorage = await _partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, _ct);
        var keyed = await partitionedStorage.TryReadAsync(
            UserProfileDso.EntityType, DataStorageKey.Create(AttributeValueDskV2.Create(code, value, caseExact: false)), _ct);
        keyed.Found.ShouldBe(indexed);
        if (indexed)
        {
            keyed.Dso.ShouldBeOfType<UserProfileDso.V2>().SubjectId.ShouldBe(subjectId.Value);
        }
        var field = new StringField(code.Value);
        var query = await partitionedStorage.QueryFieldsAsync(
            UserProfileDso.EntityType,
            [field],
            StoreQuery.Where(field.Equals(value)),
            SortParameter.Empty,
            DataRange.FromPage(1, 20),
            _ct);
        query.TotalCount.ShouldBe(indexed ? 1 : 0);
    }

    private static AttributeDefinition Definition(AttributeCode code, bool indexed, AttributeCasing casing = AttributeCasing.Insensitive) => new()
    {
        Code = code,
        AttributeType = new ScalarAttributeType(ScalarDataType.String, Casing: casing),
        Description = AttributeDescription.Create(code.Value),
        IsUnique = indexed,
        IsQueryable = indexed
    };

    private static IReadOnlyAttributeSchema ComplexSchema(bool isQueryable)
    {
        var contactType = new ComplexAttributeType(new Dictionary<AttributeCode, ComplexAttributeProperty>
        {
            [AttributeCode.Create("value")] = ComplexAttributeProperty.Of(ScalarDataType.String)
        });
        return AttributeSchemaFactory.Create(
        [
            Definition(UserName, false),
            new AttributeDefinition { Code = Contact, AttributeType = contactType, IsQueryable = isQueryable },
            new AttributeDefinition { Code = Contacts, AttributeType = new ListAttributeType(contactType), IsQueryable = isQueryable }
        ]);
    }

    private static ValidatedAttributeValueCollection Attributes(IReadOnlyAttributeSchema schema, string value)
    {
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(UserName, value);
        attributes.Set(Department, $"{value}-department");
        return attributes.Validate();
    }

    private sealed class SwitchingSchemaStore : ISchemaStore
    {
        private IReadOnlyAttributeSchema[] _schemas = [];

        internal int ReadCount { get; private set; }
        internal Func<int, Task> BeforeRead { get; set; } = _ => Task.CompletedTask;

        internal void Use(params IReadOnlyAttributeSchema[] schemas)
        {
            _schemas = schemas;
            ReadCount = 0;
        }

        public async Task<IReadOnlyAttributeSchema> GetAsync(SchemaId schemaId, Ct ct)
        {
            schemaId.ShouldBe(SchemaId.UserProfile);
            var index = ReadCount++;
            await BeforeRead(ReadCount);
            return _schemas[Math.Min(index, _schemas.Length - 1)];
        }
    }

    private sealed class OverwriteConflictResolver : IUserImportConflictResolver
    {
        internal UserSubjectId TargetSubjectId { get; set; } = UserSubjectId.New();
        internal int CallCount { get; private set; }

        public Task<UserImportConflictResolution> ResolveAsync(UserImportConflict conflict, Ct ct)
        {
            CallCount++;
            return Task.FromResult<UserImportConflictResolution>(new UserImportConflictResolution.Overwrite(TargetSubjectId));
        }
    }

    private sealed class TestServerUrls : IServerUrls
    {
        public string Origin { get; set; } = "https://example.com";
        public string? BasePath { get; set; }
    }
}
