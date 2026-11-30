// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.UserManagement;
using Duende.UserManagement.Membership;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Platform.UserManagement;

/// <summary>
/// Covers sorting, filtering and the read model/list item times for roles, added on top of the role
/// query path. <see cref="UsersServiceProviderFactory"/> registers a <see cref="FakeTimeProvider"/> before
/// storage by default, so these tests control the stored <c>created_at</c>/<c>last_updated_at</c> times
/// directly, without any extra wiring.
/// </summary>
public sealed class RoleTimestampQueryTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IRoleAdmin _roleAdmin = null!;
    private IMembershipAdmin _membershipAdmin = null!;
    private ServiceProvider _serviceProvider = null!;
    private FakeTimeProvider _timeProvider = null!;
    private int _counter;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _roleAdmin = _serviceProvider.GetRequiredService<IRoleAdmin>();
        _membershipAdmin = _serviceProvider.GetRequiredService<IMembershipAdmin>();
        _timeProvider = _serviceProvider.GetRequiredService<FakeTimeProvider>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    private string UniqueName() => $"role-ts-{Interlocked.Increment(ref _counter)}-{Guid.NewGuid():N}";

    private async Task<RoleId> CreateRoleAsync(string? name = null)
    {
        var result = await _roleAdmin.CreateAsync(new CreateRole { Name = name ?? UniqueName() }, _ct);
        result.IsSuccess.ShouldBeTrue();
        return result.Id!.Value;
    }

    [Fact]
    public async Task Query_sorted_by_created_ascending_pages_stably()
    {
        var t0 = _timeProvider.GetUtcNow();
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id3 = await CreateRoleAsync();

        var page1 = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending), Range = DataRange.FromPage(1, 2) },
            _ct);
        var page2 = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending), Range = DataRange.FromPage(2, 2) },
            _ct);

        var ids = page1.Results.Select(r => r.Id).Concat(page2.Results.Select(r => r.Id)).ToList();
        var indexOf1 = ids.IndexOf(id1);
        var indexOf2 = ids.IndexOf(id2);
        var indexOf3 = ids.IndexOf(id3);
        indexOf1.ShouldBeLessThan(indexOf2);
        indexOf2.ShouldBeLessThan(indexOf3);
        _ = t0;
    }

    [Fact]
    public async Task Query_sorted_by_created_descending_pages_stably()
    {
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id3 = await CreateRoleAsync();

        var page1 = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending), Range = DataRange.FromPage(1, 2) },
            _ct);
        var page2 = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending), Range = DataRange.FromPage(2, 2) },
            _ct);

        var ids = page1.Results.Select(r => r.Id).Concat(page2.Results.Select(r => r.Id)).ToList();
        var indexOf1 = ids.IndexOf(id1);
        var indexOf2 = ids.IndexOf(id2);
        var indexOf3 = ids.IndexOf(id3);
        indexOf3.ShouldBeLessThan(indexOf2);
        indexOf2.ShouldBeLessThan(indexOf1);
    }

    [Fact]
    public async Task Query_sorted_by_last_updated_after_update_moves_updated_role()
    {
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Re-save the oldest role (update with unchanged name) to move its LastUpdated to "now".
        var get1 = await _roleAdmin.GetAsync(id1, _ct);
        var update = get1.Item!.ToUpdate();
        var updateResult = await _roleAdmin.UpdateAsync(id1, update, get1.Version!.Value, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var ascending = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.LastUpdated, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var descending = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.LastUpdated, Duende.IdentityServer.Models.SortDirection.Descending) },
            _ct);

        var ascendingIds = ascending.Results.Select(r => r.Id).ToList();
        var descendingIds = descending.Results.Select(r => r.Id).ToList();
        ascendingIds.IndexOf(id2).ShouldBeLessThan(ascendingIds.IndexOf(id1));
        descendingIds.IndexOf(id1).ShouldBeLessThan(descendingIds.IndexOf(id2));
    }

    [Fact]
    public async Task Query_sorted_by_created_with_a_tie_pages_by_entity_id_ascending_in_both_directions()
    {
        // Both roles created at the exact same fake time.
        var id1 = await CreateRoleAsync();
        var id2 = await CreateRoleAsync();

        var ascending = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var descending = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Descending) },
            _ct);

        var ascendingIds = ascending.Results.Select(r => r.Id).ToList();
        var descendingIds = descending.Results.Select(r => r.Id).ToList();

        // entity_id tie-break is ascending in both directions: both results are in the same order.
        ascendingIds.ShouldBe(descendingIds);
        ascendingIds.ShouldContain(id1);
        ascendingIds.ShouldContain(id2);
    }

    [Fact]
    public async Task Query_with_last_updated_at_gt_expression_returns_only_matching_roles()
    {
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await CreateRoleAsync();

        var result = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Filter = SearchExpression.Create($"last_updated_at gt \"{threshold:O}\"") },
            _ct);

        var ids = result.Results.Select(r => r.Id).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Query_with_created_at_expression_returns_only_matching_roles()
    {
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await CreateRoleAsync();

        var result = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Filter = SearchExpression.Create($"created_at gt \"{threshold:O}\"") },
            _ct);

        var ids = result.Results.Select(r => r.Id).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Query_with_created_at_and_name_expression_returns_only_matching_roles()
    {
        var namePrefix = $"combined-{Guid.NewGuid():N}";
        var id1 = await CreateRoleAsync($"{namePrefix}-a");
        _timeProvider.Advance(TimeSpan.FromSeconds(90));
        var threshold = _timeProvider.GetUtcNow();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        var id2 = await CreateRoleAsync($"{namePrefix}-b");

        var result = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Filter = SearchExpression.Create($"created_at gt \"{threshold:O}\" and name sw \"{namePrefix}\"") },
            _ct);

        var ids = result.Results.Select(r => r.Id).ToList();
        ids.ShouldContain(id2);
        ids.ShouldNotContain(id1);
    }

    [Fact]
    public async Task Get_and_list_item_carry_created_and_last_updated()
    {
        var created = _timeProvider.GetUtcNow();
        var id = await CreateRoleAsync();

        var getResult = await _roleAdmin.GetAsync(id, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.Created.ShouldBe(created);
        getResult.Item.LastUpdated.ShouldBe(created);

        var queryResult = await _roleAdmin.QueryAsync(
            QueryRequest.Create<RoleFilter, RoleSortField>(new RoleFilter { Name = getResult.Item.Name.ToString() }),
            _ct);
        var listItem = queryResult.Results.ShouldHaveSingleItem();
        listItem.Created.ShouldBe(created);
        listItem.LastUpdated.ShouldBe(created);
    }

    [Fact]
    public async Task Unchanged_update_moves_last_updated_but_keeps_created()
    {
        var created = _timeProvider.GetUtcNow();
        var id = await CreateRoleAsync();

        _timeProvider.Advance(TimeSpan.FromMinutes(5));
        var get = await _roleAdmin.GetAsync(id, _ct);
        var unchangedUpdate = get.Item!.ToUpdate();
        var updateResult = await _roleAdmin.UpdateAsync(id, unchangedUpdate, get.Version!.Value, _ct);
        updateResult.IsSuccess.ShouldBeTrue();

        var afterUpdate = await _roleAdmin.GetAsync(id, _ct);
        afterUpdate.Item!.Created.ShouldBe(created);
        afterUpdate.Item.LastUpdated.ShouldBe(created + TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Attribute_name_sort_on_created_at_gives_same_order_as_typed_sort()
    {
        var id1 = await CreateRoleAsync();
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var id2 = await CreateRoleAsync();

        var typed = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Field(RoleSortField.Created, Duende.IdentityServer.Models.SortDirection.Ascending) },
            _ct);
        var byAttribute = await _roleAdmin.QueryAsync(
            new QueryRequest<RoleFilter, RoleSortField> { Sort = SortBy.Attribute(AttributeCode.Create("created_at")) },
            _ct);

        var typedIds = typed.Results.Select(r => r.Id).Where(i => i == id1 || i == id2).ToList();
        var attributeIds = byAttribute.Results.Select(r => r.Id).Where(i => i == id1 || i == id2).ToList();
        attributeIds.ShouldBe(typedIds);
    }

    /// <summary>
    /// Assigning a role to a user through <see cref="IMembershipAdmin.AssignRoleAsync"/> only creates a
    /// link row (<c>partitionedStorage.LinkAsync</c> in <c>MembershipAdmin.AssignRoleAsync</c>); it never
    /// saves the role's own row. So the role's <c>LastUpdated</c> is left unchanged, confirming decision 7.
    /// </summary>
    [Fact]
    public async Task Assigning_a_role_to_a_user_does_not_move_the_role_last_updated()
    {
        var id = await CreateRoleAsync();
        var before = (await _roleAdmin.GetAsync(id, _ct)).Item!.LastUpdated;

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var subjectId = UserSubjectId.New();
        var assignResult = await _membershipAdmin.AssignRoleAsync(subjectId, id, _ct);
        assignResult.IsSuccess.ShouldBeTrue();

        var after = (await _roleAdmin.GetAsync(id, _ct)).Item!.LastUpdated;
        after.ShouldBe(before);
    }

    /// <summary>
    /// Assigning a role to a group through <see cref="IMembershipAdmin.AssignRoleToGroupAsync"/> only
    /// creates a link row; it does not save the role's row, so <c>LastUpdated</c> is unchanged.
    /// </summary>
    [Fact]
    public async Task Assigning_a_role_to_a_group_does_not_move_the_role_last_updated()
    {
        var id = await CreateRoleAsync();
        var groupAdmin = _serviceProvider.GetRequiredService<IGroupAdmin>();
        var groupResult = await groupAdmin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        groupResult.IsSuccess.ShouldBeTrue();

        var before = (await _roleAdmin.GetAsync(id, _ct)).Item!.LastUpdated;

        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var assignResult = await _membershipAdmin.AssignRoleToGroupAsync(id, groupResult.Id!.Value, _ct);
        assignResult.IsSuccess.ShouldBeTrue();

        var after = (await _roleAdmin.GetAsync(id, _ct)).Item!.LastUpdated;
        after.ShouldBe(before);
    }

    /// <summary>
    /// Role list items returned through <see cref="IMembershipAdmin"/> (for example a user's direct roles)
    /// carry the stored times, built in <c>MembershipAdmin.ToRoleQueryResult</c> from the link query's
    /// <c>MetadataEnvelope</c>.
    /// </summary>
    [Fact]
    public async Task Roles_of_a_user_returned_via_membership_admin_carry_created_and_last_updated()
    {
        var created = _timeProvider.GetUtcNow();
        var id = await CreateRoleAsync();
        var subjectId = UserSubjectId.New();

        var assignResult = await _membershipAdmin.AssignRoleAsync(subjectId, id, _ct);
        assignResult.IsSuccess.ShouldBeTrue();

        var roles = await _membershipAdmin.GetDirectRolesAsync(subjectId, range: null, _ct);
        var listItem = roles.Results.ShouldHaveSingleItem();
        listItem.Id.ShouldBe(id);
        listItem.Created.ShouldBe(created);
        listItem.LastUpdated.ShouldBe(created);
    }
}
