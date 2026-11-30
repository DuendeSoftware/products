// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement;

/// <summary>
/// Covers sorting, filtering, and the read model/list item/projection times for user profiles, added on
/// top of the user profile query path. <see cref="UsersServiceProviderFactory"/> registers a
/// <see cref="FakeTimeProvider"/> before storage by default, so these tests control the stored
/// <c>created_at</c>/<c>last_updated_at</c> times directly, without any extra wiring.
/// </summary>
public sealed class UserProfileTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IUserProfileAdmin _admin = null!;
    private IUserAdmin _userAdmin = null!;
    private ISchemaAdmin _schemaAdmin = null!;
    private ServiceProvider _serviceProvider = null!;
    private FakeTimeProvider _timeProvider = null!;

    private static readonly AttributeCode NameAttribute = AttributeCode.Create("name");

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _admin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _userAdmin = _serviceProvider.GetRequiredService<IUserAdmin>();
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();
        _timeProvider = _serviceProvider.GetRequiredService<FakeTimeProvider>();
        await AddNonUniqueSchema(_ct);
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    private async Task AddNonUniqueSchema(Ct ct)
    {
        var definition = new AttributeDefinition
        {
            Code = NameAttribute,
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("User name attribute"),
            IsQueryable = true,
            IsUnique = true
        };
        var getResult = await _schemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(definition);
        var saveResult = getResult.Found
            ? await _schemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await _schemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    private async Task<UserSubjectId> AddUserWithNameAsync(string name, Ct ct)
    {
        var schema = await _admin.GetSchemaAsync(ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(NameAttribute, name);
        var subjectId = UserSubjectId.New();
        var result = await _admin.CreateAsync(subjectId, attributes, ct);
        result.IsSuccess.ShouldBeTrue();
        return subjectId;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_pages_stably()
    {
        var id1 = await AddUserWithNameAsync("created-asc-1", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await AddUserWithNameAsync("created-asc-2", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id3 = await AddUserWithNameAsync("created-asc-3", _ct);

        var page1 = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending), Range = DataRange.FromPage(1, 2) },
            _ct);
        var page2 = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending), Range = DataRange.FromPage(2, 2) },
            _ct);

        var ids = page1.Results.Select(p => p.SubjectId).Concat(page2.Results.Select(p => p.SubjectId)).ToList();
        var indexOf1 = ids.IndexOf(id1);
        var indexOf2 = ids.IndexOf(id2);
        var indexOf3 = ids.IndexOf(id3);
        indexOf1.ShouldBeLessThan(indexOf2);
        indexOf2.ShouldBeLessThan(indexOf3);
    }

    [Fact]
    public async Task Query_sorted_by_created_descending_pages_stably()
    {
        var id1 = await AddUserWithNameAsync("created-desc-1", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await AddUserWithNameAsync("created-desc-2", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id3 = await AddUserWithNameAsync("created-desc-3", _ct);

        var page1 = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending), Range = DataRange.FromPage(1, 2) },
            _ct);
        var page2 = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending), Range = DataRange.FromPage(2, 2) },
            _ct);

        var ids = page1.Results.Select(p => p.SubjectId).Concat(page2.Results.Select(p => p.SubjectId)).ToList();
        var indexOf1 = ids.IndexOf(id1);
        var indexOf2 = ids.IndexOf(id2);
        var indexOf3 = ids.IndexOf(id3);
        indexOf3.ShouldBeLessThan(indexOf2);
        indexOf2.ShouldBeLessThan(indexOf1);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_updated_profile()
    {
        var id1 = await AddUserWithNameAsync("last-updated-1", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await AddUserWithNameAsync("last-updated-2", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Re-save the oldest profile (update with unchanged values) to move its LastUpdated to "now".
        var get1 = await _admin.GetAsync(id1, _ct);
        var updateResult = await _admin.UpdateAsync(id1, get1.Item!.ToUpdate(), get1.Version!.Value, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var ascending = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.LastUpdated, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var descending = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.LastUpdated, Duende.IdentityServer.Models.SortDirection.Descending) },
            _ct);

        var ascendingIds = ascending.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();
        var descendingIds = descending.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();
        ascendingIds.IndexOf(id2).ShouldBeLessThan(ascendingIds.IndexOf(id1));
        descendingIds.IndexOf(id1).ShouldBeLessThan(descendingIds.IndexOf(id2));
    }

    [Fact]
    public async Task Query_sorted_by_created_with_a_tie_pages_by_entity_id_ascending_in_both_directions()
    {
        // Both profiles created at the exact same fake time.
        var id1 = await AddUserWithNameAsync("tie-1", _ct);
        var id2 = await AddUserWithNameAsync("tie-2", _ct);

        var ascending = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var descending = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending) },
            _ct);

        var ascendingIds = ascending.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();
        var descendingIds = descending.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();

        // entity_id tie-break is ascending in both directions: both results are in the same order.
        // Don't assume the (random) subject-id ordering mirrors the storage entity_id ordering: just
        // check both directions agree with each other.
        ascendingIds.ShouldBe(descendingIds);
        ascendingIds.ShouldContain(id1);
        ascendingIds.ShouldContain(id2);
    }

    [Fact]
    public async Task Query_with_last_updated_at_gt_expression_returns_only_matching_profiles()
    {
        var id1 = await AddUserWithNameAsync("gt-last-updated-1", _ct);
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await AddUserWithNameAsync("gt-last-updated-2", _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = SearchExpression.Create($"last_updated_at gt \"{threshold:O}\"") },
            _ct);

        var ids = result.Results.Select(p => p.SubjectId).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Query_with_created_at_expression_returns_only_matching_profiles()
    {
        var id1 = await AddUserWithNameAsync("gt-created-1", _ct);
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await AddUserWithNameAsync("gt-created-2", _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = SearchExpression.Create($"created_at gt \"{threshold:O}\"") },
            _ct);

        var ids = result.Results.Select(p => p.SubjectId).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Query_with_created_at_and_name_expression_returns_only_matching_profiles()
    {
        var namePrefix = $"combined-{Guid.NewGuid():N}";
        var id1 = await AddUserWithNameAsync($"{namePrefix}-a", _ct);
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await AddUserWithNameAsync($"{namePrefix}-b", _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = SearchExpression.Create($"created_at gt \"{threshold:O}\" and name sw \"{namePrefix}\"") },
            _ct);

        var ids = result.Results.Select(p => p.SubjectId).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Get_get_by_attribute_list_item_and_projection_carry_created_and_last_updated()
    {
        var created = _timeProvider.GetUtcNow();
        var id = await AddUserWithNameAsync("read-model-times", _ct);

        var getResult = await _admin.GetAsync(id, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.Created.ShouldBe(created);
        getResult.Item.LastUpdated.ShouldBe(created);

        var byAttributeResult = await _admin.GetByAttributeAsync(NameAttribute, "read-model-times", _ct);
        byAttributeResult.Found.ShouldBeTrue();
        byAttributeResult.Item!.Created.ShouldBe(created);
        byAttributeResult.Item.LastUpdated.ShouldBe(created);

        var filter = (FilterBy<UserProfileFilter>)SearchExpression.Create("name eq \"read-model-times\"");
        var queryResult = await _admin.QueryAsync(new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter }, _ct);
        var listItem = queryResult.Results.ShouldHaveSingleItem();
        listItem.Created.ShouldBe(created);
        listItem.LastUpdated.ShouldBe(created);

        var projectionResult = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Filter = filter },
            [NameAttribute],
            _ct);
        var projection = projectionResult.Results.ShouldHaveSingleItem();
        projection.Created.ShouldBe(created);
        projection.LastUpdated.ShouldBe(created);
    }

    [Fact]
    public async Task Unchanged_update_moves_last_updated_but_keeps_created()
    {
        var created = _timeProvider.GetUtcNow();
        var id = await AddUserWithNameAsync("unchanged-update", _ct);

        _timeProvider.Advance(TimeSpan.FromMinutes(5));
        var get = await _admin.GetAsync(id, _ct);
        var updateResult = await _admin.UpdateAsync(id, get.Item!.ToUpdate(), get.Version!.Value, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _admin.GetAsync(id, _ct);
        afterUpdate.Item!.Created.ShouldBe(created);
        afterUpdate.Item.LastUpdated.ShouldBe(created + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Attribute_name_sort_on_created_at_gives_same_order_as_typed_sort()
    {
        var id1 = await AddUserWithNameAsync("attr-sort-1", _ct);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await AddUserWithNameAsync("attr-sort-2", _ct);

        var typed = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Field(UserProfileSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var byAttribute = await _admin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField> { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) },
            _ct);

        var typedIds = typed.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();
        var attributeIds = byAttribute.Results.Select(p => p.SubjectId).Where(i => i == id1 || i == id2).ToList();
        attributeIds.ShouldBe(typedIds);
    }

    /// <summary>
    /// Changing the user's active state goes through <c>UserAdmin.TrySetIsActiveAsync</c>, which (when a
    /// profile exists) rewrites the profile's own row with
    /// <see cref="Duende.UserManagement.Profiles.Internal.Storage.UserProfileRepository.UpdateAspectOnlyBatchOperation"/>
    /// in the same batch as the user record. This is a save of the profile's row, so it moves the
    /// profile's <c>LastUpdated</c> (the user accepted this consequence of decision 6: "last updated" is
    /// the time of the last successful save, whatever changed).
    /// </summary>
    [Fact]
    public async Task Changing_the_users_active_state_moves_the_profiles_last_updated()
    {
        var id = await AddUserWithNameAsync("active-state-change", _ct);
        var before = (await _admin.GetAsync(id, _ct)).Item!.LastUpdated;

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var setResult = await _userAdmin.TrySetIsActiveAsync(id, isActive: false, _ct);
        setResult.ShouldBeTrue();

        var after = (await _admin.GetAsync(id, _ct)).Item!.LastUpdated;
        after.ShouldBeGreaterThan(before);
    }
}
