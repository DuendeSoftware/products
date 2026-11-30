// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.UserManagement;
using Duende.UserManagement.Membership;
using Microsoft.Extensions.DependencyInjection;

using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;

namespace Duende.Platform.UserManagement;

public sealed class GroupAdminIntegrationTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IGroupAdmin _admin = null!;
    private ServiceProvider _serviceProvider = null!;
    private int _counter;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _admin = _serviceProvider.GetRequiredService<IGroupAdmin>();
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    private string UniqueName() => $"group-{Interlocked.Increment(ref _counter)}-{Guid.NewGuid():N}";

    private static GroupId NonExistentId() => GroupId.New();

    [Fact]
    public async Task CreateAsync_with_valid_group_returns_success()
    {
        var dto = new CreateGroup { Name = UniqueName() };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Id.ShouldNotBeNull();
        _ = result.Version.ShouldNotBeNull();
    }

    [Fact]
    public async Task CreateAsync_with_name_and_description_returns_success()
    {
        var dto = new CreateGroup
        {
            Name = UniqueName(),
            Description = "A test group description"
        };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeTrue();
        _ = result.Id.ShouldNotBeNull();
    }

    [Fact]
    public async Task CreateAsync_with_duplicate_name_returns_error()
    {
        var name = UniqueName();
        var dto1 = new CreateGroup { Name = name };
        var dto2 = new CreateGroup { Name = name };

        (await _admin.CreateAsync(dto1, _ct)).IsSuccess.ShouldBeTrue();
        var result = await _admin.CreateAsync(dto2, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Create_with_empty_name_returns_validation_failed()
    {
        var dto = new CreateGroup { Name = string.Empty };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Fact]
    public async Task GetAsync_with_existing_group_returns_group()
    {
        var name = UniqueName();
        var dto = new CreateGroup { Name = name };
        var createResult = await _admin.CreateAsync(dto, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);

        getResult.Found.ShouldBeTrue();
        _ = getResult.Item.ShouldNotBeNull();
        getResult.Item.Name.ShouldBe(name);
        _ = getResult.Version.ShouldNotBeNull();
    }

    [Fact]
    public async Task GetAsync_with_non_existent_id_returns_not_found()
    {
        var result = await _admin.GetAsync(NonExistentId(), _ct);

        result.Found.ShouldBeFalse();
        result.Item.ShouldBeNull();
    }

    [Fact]
    public async Task GetAsync_returns_description_when_set()
    {
        const string description = "round-trip description";
        var dto = new CreateGroup { Name = UniqueName(), Description = description };
        var createResult = await _admin.CreateAsync(dto, _ct);

        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);

        getResult.Found.ShouldBeTrue();
        getResult.Item!.Description.ShouldBe(description);
    }

    [Fact]
    public async Task Get_to_update_modify_update_round_trip_persists_changes()
    {
        var dto = new CreateGroup { Name = UniqueName(), Description = "Original" };
        var createResult = await _admin.CreateAsync(dto, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var current = await _admin.GetAsync(createResult.Id!.Value, _ct);
        var update = current.Item!.ToUpdate();
        update.Description = "Updated";

        var updateResult = await _admin.UpdateAsync(createResult.Id!.Value, update, current.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue();
        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);
        getResult.Item!.Description.ShouldBe("Updated");
    }

    [Fact]
    public async Task UpdateAsync_with_valid_changes_returns_success()
    {
        var dto = new CreateGroup { Name = UniqueName(), Description = "Original" };
        var createResult = await _admin.CreateAsync(dto, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var updatedDto = new UpdateGroup { Name = dto.Name, Description = "Updated" };
        var updateResult = await _admin.UpdateAsync(createResult.Id!.Value, updatedDto, createResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue();
        updateResult.Version.ShouldNotBe(createResult.Version);
    }

    [Fact]
    public async Task UpdateAsync_can_verify_change_persisted()
    {
        var dto = new CreateGroup { Name = UniqueName() };
        var createResult = await _admin.CreateAsync(dto, _ct);

        var newName = UniqueName();
        var updatedDto = new UpdateGroup { Name = newName };
        _ = await _admin.UpdateAsync(createResult.Id!.Value, updatedDto, createResult.Version!.Value, _ct);

        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);
        getResult.Found.ShouldBeTrue();
        getResult.Item!.Name.ShouldBe(newName);
    }

    [Fact]
    public async Task UpdateAsync_with_wrong_version_returns_version_conflict()
    {
        var dto = new CreateGroup { Name = UniqueName() };
        var createResult = await _admin.CreateAsync(dto, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        DataVersion wrongVersion = 999;
        var result = await _admin.UpdateAsync(createResult.Id!.Value, new UpdateGroup { Name = dto.Name }, wrongVersion, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Update_group_with_empty_name_returns_validation_failed()
    {
        var dto = new CreateGroup { Name = UniqueName() };
        var createResult = await _admin.CreateAsync(dto, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var result = await _admin.UpdateAsync(createResult.Id!.Value, new UpdateGroup { Name = string.Empty }, createResult.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Fact]
    public async Task UpdateAsync_with_non_existent_id_returns_error()
    {
        var dto = new UpdateGroup { Name = UniqueName() };

        DataVersion version = 1;
        var result = await _admin.UpdateAsync(NonExistentId(), dto, version, _ct);

        result.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task UpdateAsync_with_duplicate_name_returns_error()
    {
        var nameA = UniqueName();
        var nameB = UniqueName();
        var createA = await _admin.CreateAsync(new CreateGroup { Name = nameA }, _ct);
        var createB = await _admin.CreateAsync(new CreateGroup { Name = nameB }, _ct);
        createA.IsSuccess.ShouldBeTrue();
        createB.IsSuccess.ShouldBeTrue();

        var updatedDto = new UpdateGroup { Name = nameA };
        var result = await _admin.UpdateAsync(createB.Id!.Value, updatedDto, createB.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task DeleteAsync_with_existing_group_returns_success()
    {
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var deleteResult = await _admin.DeleteAsync(createResult.Id!.Value, _ct);

        deleteResult.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task DeleteAsync_resource_no_longer_accessible()
    {
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        _ = await _admin.DeleteAsync(createResult.Id!.Value, _ct);

        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);

        getResult.Found.ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteAsync_with_non_existent_id_returns_error()
    {
        var result = await _admin.DeleteAsync(NonExistentId(), _ct);

        result.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task QueryAsync_with_no_filter_returns_all_groups()
    {
        _ = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        _ = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        _ = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);

        var result = await _admin.QueryAsync(QueryRequest.Create<GroupFilter, GroupSortField>(), _ct);

        result.Results.Count.ShouldBeGreaterThanOrEqualTo(3);
    }

    [Fact]
    public async Task QueryAsync_with_name_filter_returns_matching_groups()
    {
        var uniquePrefix = $"filter-{Guid.NewGuid():N}";
        var name = $"{uniquePrefix}-group";
        _ = await _admin.CreateAsync(new CreateGroup { Name = name }, _ct);

        var result = await _admin.QueryAsync(QueryRequest.Create<GroupFilter, GroupSortField>(new GroupFilter { Name = uniquePrefix }), _ct);

        result.Results.ShouldContain(r => r.Name == name);
    }

    [Fact]
    public async Task QueryAsync_with_description_filter_returns_matching_groups()
    {
        var uniqueDesc = $"desc-{Guid.NewGuid():N}";
        var dto = new CreateGroup
        {
            Name = UniqueName(),
            Description = uniqueDesc
        };
        _ = await _admin.CreateAsync(dto, _ct);

        var result = await _admin.QueryAsync(QueryRequest.Create<GroupFilter, GroupSortField>(new GroupFilter { Description = uniqueDesc }), _ct);

        result.Results.ShouldContain(r => r.Description != null && r.Description.ToString() == uniqueDesc);
    }

    [Fact]
    public async Task QueryAsync_with_pagination_returns_paged_results()
    {
        for (var i = 0; i < 5; i++)
        {
            _ = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        }

        var result = await _admin.QueryAsync(QueryRequest.Create<GroupFilter, GroupSortField>(DataRange.FromPage(1, 2)), _ct);

        result.Results.Count.ShouldBeLessThanOrEqualTo(2);
    }

    [Fact]
    public async Task QueryAsync_with_sort_ascending_returns_sorted_results()
    {
        var name1 = $"aaa-{Guid.NewGuid():N}";
        var name2 = $"zzz-{Guid.NewGuid():N}";
        _ = await _admin.CreateAsync(new CreateGroup { Name = name2 }, _ct);
        _ = await _admin.CreateAsync(new CreateGroup { Name = name1 }, _ct);

        var result = await _admin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(SortBy.Field(GroupSortField.Name, Duende.IdentityServer.Models.SortDirection.Ascending)),
            _ct);

        var names = result.Results.Select(r => r.Name.ToString()).ToList();
        var sortedNames = names.OrderBy(n => n).ToList();
        names.ShouldBe(sortedNames);
    }

    [Fact]
    public async Task QueryAsync_with_sort_descending_returns_sorted_results()
    {
        var name1 = $"aaa-{Guid.NewGuid():N}";
        var name2 = $"zzz-{Guid.NewGuid():N}";
        _ = await _admin.CreateAsync(new CreateGroup { Name = name1 }, _ct);
        _ = await _admin.CreateAsync(new CreateGroup { Name = name2 }, _ct);

        var result = await _admin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(SortBy.Field(GroupSortField.Name, Duende.IdentityServer.Models.SortDirection.Descending)),
            _ct);

        var names = result.Results.Select(r => r.Name.ToString()).ToList();
        var sortedNames = names.OrderByDescending(n => n).ToList();
        names.ShouldBe(sortedNames);
    }

    [Fact]
    public async Task QueryAsync_with_name_and_description_filter_returns_intersection()
    {
        var uniquePrefix = $"intersect-{Guid.NewGuid():N}";
        var uniqueDesc = $"desc-{Guid.NewGuid():N}";

        // Matches both name and description
        var matchingDto = new CreateGroup
        {
            Name = $"{uniquePrefix}-match",
            Description = uniqueDesc
        };
        _ = await _admin.CreateAsync(matchingDto, _ct);

        // Matches name but not description
        _ = await _admin.CreateAsync(new CreateGroup { Name = $"{uniquePrefix}-no-desc" }, _ct);

        // Matches description but not name
        _ = await _admin.CreateAsync(new CreateGroup
        {
            Name = UniqueName(),
            Description = uniqueDesc
        }, _ct);

        var result = await _admin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(new GroupFilter { Name = uniquePrefix, Description = uniqueDesc }),
            _ct);

        result.Results.Count.ShouldBe(1);
        result.Results.ElementAt(0).Name.ShouldBe((GroupName)matchingDto.Name);
    }

    [Fact]
    public async Task ExternalId_is_returned_by_get_and_found_by_search_expression_after_create()
    {
        var externalId = $"ext-{Guid.NewGuid():N}";
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName(), ExternalId = externalId }, _ct);
        createResult.IsSuccess.ShouldBeTrue();
        _ = await _admin.CreateAsync(new CreateGroup { Name = UniqueName(), ExternalId = $"other-{Guid.NewGuid():N}" }, _ct);

        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);
        var query = await _admin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(
                SearchExpression.Create($"externalId eq \"{externalId}\"")),
            _ct);

        getResult.Item!.ExternalId.ShouldBe(externalId);
        var item = query.Results.Single();
        item.Id.ShouldBe(createResult.Id!.Value);
        item.ExternalId.ShouldBe((GroupExternalId)externalId);
    }

    [Fact]
    public async Task QueryAsync_with_display_name_expression_returns_matching_groups()
    {
        var uniquePrefix = $"expr-{Guid.NewGuid():N}";
        var name = $"{uniquePrefix}-group";
        _ = await _admin.CreateAsync(new CreateGroup { Name = name }, _ct);

        var result = await _admin.QueryAsync(
            new QueryRequest<GroupFilter, GroupSortField> { Filter = SearchExpression.Create($"displayName sw \"{uniquePrefix}\"") },
            _ct);

        result.Results.ShouldContain(g => g.Name == (GroupName)name);
    }

    [Fact]
    public async Task QueryAsync_with_unknown_field_in_expression_fails_with_invalid_query_exception()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<GroupFilter, GroupSortField> { Filter = SearchExpression.Create("colour eq \"red\"") },
                _ct));

        ex.Field.ShouldBe("colour");
        ex.Reason.ShouldBe(InvalidQueryReason.UnknownAttribute);
    }

    [Fact]
    public async Task QueryAsync_with_attribute_sort_fails_with_invalid_query_exception()
    {
        var ex = await Should.ThrowAsync<InvalidQueryException>(() =>
            _admin.QueryAsync(
                new QueryRequest<GroupFilter, GroupSortField> { Sort = SortBy.Attribute(AttributeCode.Create("tier")) },
                _ct));

        ex.Field.ShouldBe("tier");
    }

    [Fact]
    public async Task QueryAsync_with_typed_filter_still_works_alongside_expressions()
    {
        var uniquePrefix = $"typed-{Guid.NewGuid():N}";
        var name = $"{uniquePrefix}-group";
        _ = await _admin.CreateAsync(new CreateGroup { Name = name }, _ct);

        var result = await _admin.QueryAsync(
            QueryRequest.Create<GroupFilter, GroupSortField>(new GroupFilter { Name = uniquePrefix }),
            _ct);

        result.Results.ShouldContain(g => g.Name == (GroupName)name);
    }

    [Fact]
    public async Task UpdateAsync_can_change_and_then_remove_externalId()
    {
        var createResult = await _admin.CreateAsync(
            new CreateGroup { Name = UniqueName(), ExternalId = "before" }, _ct);
        var id = createResult.Id!.Value;
        var name = (await _admin.GetAsync(id, _ct)).Item!.Name;

        var changed = await _admin.UpdateAsync(
            id, new UpdateGroup { Name = name, ExternalId = "after" }, createResult.Version!.Value, _ct);
        changed.IsSuccess.ShouldBeTrue();
        (await _admin.GetAsync(id, _ct)).Item!.ExternalId.ShouldBe("after");

        var removed = await _admin.UpdateAsync(id, new UpdateGroup { Name = name }, changed.Version!.Value, _ct);
        removed.IsSuccess.ShouldBeTrue();
        (await _admin.GetAsync(id, _ct)).Item!.ExternalId.ShouldBeNull();
    }

    [Fact]
    public async Task Update_with_null_description_clears_previously_set_description()
    {
        var createResult = await _admin.CreateAsync(
            new CreateGroup { Name = UniqueName(), Description = "Original" }, _ct);
        createResult.IsSuccess.ShouldBeTrue();
        var name = (await _admin.GetAsync(createResult.Id!.Value, _ct)).Item!.Name;

        var updateResult = await _admin.UpdateAsync(
            createResult.Id!.Value, new UpdateGroup { Name = name, Description = null }, createResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue();
        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);
        getResult.Item!.Description.ShouldBeNull();
    }

    [Fact]
    public async Task Update_with_null_description_and_external_id_clears_both_from_non_null_values()
    {
        var createResult = await _admin.CreateAsync(
            new CreateGroup { Name = UniqueName(), Description = "Original", ExternalId = "original-ext" }, _ct);
        createResult.IsSuccess.ShouldBeTrue();
        var name = (await _admin.GetAsync(createResult.Id!.Value, _ct)).Item!.Name;

        var updateResult = await _admin.UpdateAsync(
            createResult.Id!.Value, new UpdateGroup { Name = name, Description = null, ExternalId = null }, createResult.Version!.Value, _ct);

        updateResult.IsSuccess.ShouldBeTrue();
        var getResult = await _admin.GetAsync(createResult.Id!.Value, _ct);
        getResult.Item!.Description.ShouldBeNull();
        getResult.Item!.ExternalId.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    public async Task Create_with_null_or_whitespace_name_returns_validation_failed(string? name)
    {
        var dto = new CreateGroup { Name = name! };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    public async Task Update_with_null_or_whitespace_name_returns_validation_failed(string? name)
    {
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        createResult.IsSuccess.ShouldBeTrue();

        var result = await _admin.UpdateAsync(
            createResult.Id!.Value, new UpdateGroup { Name = name! }, createResult.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task Create_with_empty_or_whitespace_description_returns_validation_failed(string description)
    {
        var dto = new CreateGroup { Name = UniqueName(), Description = description };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task Update_with_empty_or_whitespace_description_returns_validation_failed(string description)
    {
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        createResult.IsSuccess.ShouldBeTrue();
        var name = (await _admin.GetAsync(createResult.Id!.Value, _ct)).Item!.Name;

        var result = await _admin.UpdateAsync(
            createResult.Id!.Value, new UpdateGroup { Name = name, Description = description }, createResult.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task Create_with_empty_or_whitespace_external_id_returns_validation_failed(string externalId)
    {
        var dto = new CreateGroup { Name = UniqueName(), ExternalId = externalId };

        var result = await _admin.CreateAsync(dto, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task Update_with_empty_or_whitespace_external_id_returns_validation_failed(string externalId)
    {
        var createResult = await _admin.CreateAsync(new CreateGroup { Name = UniqueName() }, _ct);
        createResult.IsSuccess.ShouldBeTrue();
        var name = (await _admin.GetAsync(createResult.Id!.Value, _ct)).Item!.Name;

        var result = await _admin.UpdateAsync(
            createResult.Id!.Value, new UpdateGroup { Name = name, ExternalId = externalId }, createResult.Version!.Value, _ct);

        result.IsSuccess.ShouldBeFalse();
        result.Errors.ShouldNotBeEmpty();
        result.Errors![0].Code.ShouldBe("validation_failed");
    }
}
