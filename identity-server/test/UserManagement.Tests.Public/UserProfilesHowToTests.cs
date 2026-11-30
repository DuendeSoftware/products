// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.DataExtensions;
using Duende.UserManagement;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Scim;
using Microsoft.Extensions.DependencyInjection;

using Duende.IdentityServer.Models;

namespace Duende.Platform.UserManagement;

public sealed class UserProfilesHowToTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IUserProfileAdmin _profileAdmin = null!;
    private IUserProfileSelfService _profileSelfService = null!;
    private ISchemaAdmin _schemaAdmin = null!;
    private ServiceProvider _serviceProvider = null!;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _profileAdmin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _profileSelfService = _serviceProvider.GetRequiredService<IUserProfileSelfService>();
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();
        await EnsureProfileSchemaAsync(_ct);
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    /// <summary>
    /// Fixture setup only: registers an email/department/name schema, mirroring what the registration
    /// how-tos (<c>BuiltInSchemas.UserProfile</c> + <c>Extend</c>) set up through
    /// <c>AddInMemoryDataExtensionSchemas</c>/<c>AddDynamicSchemas</c> in an IdentityServer host.
    /// </summary>
    private async Task EnsureProfileSchemaAsync(Ct ct)
    {
        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.UserProfile,
            AttributeDefinitions =
            [
                new AttributeDefinition
                {
                    Code = AttributeCode.Create("email"),
                    AttributeType = new ScalarAttributeType(ScalarDataType.String),
                    IsUnique = true,
                    IsRequired = true
                },
                new AttributeDefinition
                {
                    Code = AttributeCode.Create("name"),
                    AttributeType = new ScalarAttributeType(ScalarDataType.String)
                },
                new AttributeDefinition
                {
                    Code = AttributeCode.Create("department"),
                    AttributeType = new ScalarAttributeType(ScalarDataType.String)
                }
            ]
        };
        var saveResult = await _schemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue($"Failed to create schema: {saveResult}");
    }

#pragma warning disable IDE0022 // Use expression body for method: a block body is required so a begin-snippet/end-snippet pair can wrap only the statements, not the signature.
    private static async Task<UserProfile> CreateProfile(
        IUserProfileAdmin profileAdmin, UserSubjectId subjectId, string email, string name, string department, Ct ct)
    {
        // begin-snippet: profile-create
        var schema = await profileAdmin.GetSchemaAsync(ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("email"), email);
        attributes.Set(AttributeCode.Create("name"), name);
        attributes.Set(AttributeCode.Create("department"), department);

        var createResult = await profileAdmin.CreateAsync(subjectId, attributes, ct);
        if (!createResult.IsSuccess)
        {
            throw new InvalidOperationException($"Failed to create profile: {createResult}");
        }

        var profile = (await profileAdmin.GetAsync(subjectId, ct)).Item;
        // end-snippet

        return profile ?? throw new InvalidOperationException("A profile for this subject already exists.");
    }

    private static async Task<UserProfile> UpdateOwnName(
        IUserProfileSelfService profileSelfService, UserSubjectId subjectId, string newName, Ct ct)
    {
        // begin-snippet: profile-self-service-update
        var profile = await profileSelfService.TryGetAsync(subjectId, ct)
            ?? throw new InvalidOperationException("No profile found for this subject.");

        var attributes = profile.ToUpdate();
        attributes.Set(AttributeCode.Create("name"), newName);

        var updated = await profileSelfService.TryUpdateAsync(subjectId, attributes.Validate(), ct);
        // end-snippet

        return updated ?? throw new InvalidOperationException("No profile found for this subject.");
    }

    private static async Task<UserProfile?> FindByEmail(IUserProfileAdmin profileAdmin, string email, Ct ct)
    {
        // begin-snippet: profile-find-by-unique-attribute
        var found = await profileAdmin.GetByAttributeAsync(AttributeCode.Create("email"), email, ct);
        // end-snippet

        return found.Item;
    }

    /// <summary>
    /// Re-saves every user profile, as the "save users again after upgrading to 8.1" how-to instructs: page
    /// through all users with <see cref="IUserProfileAdmin.QueryAsync(QueryRequest{UserProfileFilter, UserProfileSortField}, Ct)"/> sorted on the
    /// system-maintained <c>created_at</c> field, then read and re-save each one through the admin update
    /// API with the version from that read, retrying on a concurrent write. <c>created_at</c> is resolved
    /// directly by the query engine (see <c>AttributeTypeResolver</c>), so paging works the same regardless
    /// of the profile schema in use — unlike sorting by a schema attribute (for example <c>email</c>),
    /// which only works if that attribute is defined. Paging is stable even though <c>created_at</c> isn't
    /// unique: every page's continuation token also carries the last subject's id as a tiebreaker. Returns
    /// the subject IDs that failed to re-save, with the error that stopped each one, so the caller can
    /// report them.
    /// </summary>
    internal static async Task<IReadOnlyList<(UserSubjectId SubjectId, StorageError Error)>> ResaveAllUsers(
        IUserProfileAdmin profileAdmin, int pageSize, Ct ct)
    {
        // begin-snippet: profile-resave-after-upgrade
        const int maxAttemptsPerUser = 5;
        var failures = new List<(UserSubjectId SubjectId, StorageError Error)>();
        var range = DataRange.FromContinuationToken(null, pageSize);

        do
        {
            var page = await profileAdmin.QueryAsync(
                new QueryRequest<UserProfileFilter, UserProfileSortField>
                {
                    Sort = SortBy.Attribute(AttributeCode.Create("created_at")),
                    Range = range
                }, ct);

            foreach (var summary in page.Results)
            {
                StorageError? lastError = null;

                for (var attempt = 0; attempt < maxAttemptsPerUser; attempt++)
                {
                    var current = await profileAdmin.GetAsync(summary.SubjectId, ct);
                    if (!current.Found)
                    {
                        // The profile was removed between the query and this read: nothing to re-save.
                        lastError = null;
                        break;
                    }

                    var saveResult = await profileAdmin.UpdateAsync(
                        summary.SubjectId, current.Item.ToUpdate(), current.Version.Value, ct);
                    if (saveResult.IsSuccess)
                    {
                        lastError = null;
                        break;
                    }

                    lastError = saveResult.Errors[0];
                    if (lastError.Code != StorageErrorCodes.VersionConflict)
                    {
                        // duplicate_value (a uniqueness collision) or another error: not resolved by
                        // retrying with a fresh read. Report it so an operator can fix it.
                        break;
                    }

                    // version_conflict: another write raced this re-save between the read above and the
                    // update. Re-read the latest version and try again.
                }

                if (lastError is not null)
                {
                    failures.Add((summary.SubjectId, lastError));
                }
            }

            range = page.HasNextResults && page.ResultsToken is { } nextToken
                ? DataRange.FromContinuationToken(nextToken, pageSize)
                : null;
        }
        while (range is not null);
        // end-snippet

        return failures;
    }

    private static async Task<(IReadOnlyList<UserProfileAttributeProjection> Page, string? NextToken)> QueryDepartmentPage(
        IUserProfileAdmin profileAdmin, string department, string? continuationToken, Ct ct)
    {
        // begin-snippet: profile-query-projection
        var range = DataRange.FromContinuationToken(continuationToken is null ? null : (ContinuationToken)continuationToken, 1);

        // The filter language's string literals use backslash escapes, so a literal containing a
        // quote or a backslash must escape both before being embedded in the search expression.
        var escapedDepartment = department.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

        var page = await profileAdmin.QueryAsync(
            new QueryRequest<UserProfileFilter, UserProfileSortField>
            {
                Filter = SearchExpression.Create($"department eq \"{escapedDepartment}\""),
                Sort = SortBy.Attribute(AttributeCode.Create("email")),
                Range = range
            },
            [AttributeCode.Create("email"), AttributeCode.Create("department")],
            ct);
        // end-snippet

        return (page.Results.ToList(), page.ResultsToken);
    }
#pragma warning restore IDE0022

    [Fact]
    public async Task Creating_a_profile_returns_the_stored_attributes()
    {
        var subjectId = UserSubjectId.New();

        var profile = await CreateProfile(_profileAdmin, subjectId, "lee@example.com", "Lee Example", "engineering", _ct);

        profile.SubjectId.ShouldBe(subjectId);
        profile.Attributes[AttributeCode.Create("email")].UntypedValue.ShouldBe("lee@example.com");
    }

    [Fact]
    public async Task Self_service_update_changes_only_the_edited_attribute()
    {
        var subjectId = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, subjectId, "morgan@example.com", "Morgan Example", "sales", _ct);

        var updated = await UpdateOwnName(_profileSelfService, subjectId, "M. Example", _ct);

        updated.Attributes[AttributeCode.Create("name")].UntypedValue.ShouldBe("M. Example");
        updated.Attributes[AttributeCode.Create("email")].UntypedValue.ShouldBe("morgan@example.com");
    }

    [Fact]
    public async Task Finding_by_a_unique_attribute_returns_the_matching_profile()
    {
        var subjectId = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, subjectId, "robin@example.com", "Robin Example", "support", _ct);

        var found = await FindByEmail(_profileAdmin, "robin@example.com", _ct);

        _ = found.ShouldNotBeNull();
        found.SubjectId.ShouldBe(subjectId);
    }
    [Fact]
    public async Task Finding_by_a_unique_attribute_with_no_match_returns_null()
    {
        var found = await FindByEmail(_profileAdmin, $"missing-{Guid.NewGuid():N}@example.com", _ct);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task Query_projection_returns_only_the_requested_attributes()
    {
        var subjectId = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, subjectId, "sam@example.com", "Sam Example", "engineering", _ct);

        var (page, _) = await QueryDepartmentPage(_profileAdmin, "engineering", null, _ct);

        var projection = page.Single(p => p.SubjectId == subjectId);
        projection.Contains(AttributeCode.Create("email")).ShouldBeTrue();
        projection.Contains(AttributeCode.Create("department")).ShouldBeTrue();
        projection.Contains(AttributeCode.Create("name")).ShouldBeFalse();
    }

    [Fact]
    public async Task Query_projection_pages_through_results_with_a_continuation_token()
    {
        var department = $"dept-{Guid.NewGuid():N}";
        var first = UserSubjectId.New();
        var second = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, first, "first@example.com", "First Example", department, _ct);
        _ = await CreateProfile(_profileAdmin, second, "second@example.com", "Second Example", department, _ct);

        var (firstPage, nextToken) = await QueryDepartmentPage(_profileAdmin, department, null, _ct);
        _ = nextToken.ShouldNotBeNull();
        var (secondPage, _) = await QueryDepartmentPage(_profileAdmin, department, nextToken, _ct);

        firstPage.Count.ShouldBe(1);
        secondPage.Count.ShouldBe(1);
        var seenSubjects = firstPage.Concat(secondPage).Select(p => p.SubjectId).ToList();
        seenSubjects.ShouldContain(first);
        seenSubjects.ShouldContain(second);
    }

    [Fact]
    public async Task Resaving_all_users_visits_every_user_across_multiple_pages()
    {
        var first = UserSubjectId.New();
        var second = UserSubjectId.New();
        var third = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, first, $"first-{Guid.NewGuid():N}@example.com", "First Example", "engineering", _ct);
        _ = await CreateProfile(_profileAdmin, second, $"second-{Guid.NewGuid():N}@example.com", "Second Example", "engineering", _ct);
        _ = await CreateProfile(_profileAdmin, third, $"third-{Guid.NewGuid():N}@example.com", "Third Example", "engineering", _ct);

        var recordingAdmin = new RecordingUserProfileAdmin(_profileAdmin);

        var failures = await ResaveAllUsers(recordingAdmin, pageSize: 1, _ct);

        // Every subject must have gone through an actual UpdateAsync call. This is what a loop that
        // stops after the first page (or never pages at all) would fail: with 3 users and pageSize 1, that
        // bug would still leave `failures` empty and every profile readable, so those alone wouldn't catch
        // it.
        failures.ShouldBeEmpty();
        recordingAdmin.UpdatedSubjectIds.ShouldBe([first, second, third], ignoreOrder: true);
    }

    /// <summary>
    /// Wraps a real <see cref="IUserProfileAdmin"/> to record which subjects were actually re-saved, so a
    /// test can tell a resave pass that visited every page from one that silently stopped early.
    /// </summary>
    private sealed class RecordingUserProfileAdmin(IUserProfileAdmin inner) : IUserProfileAdmin
    {
        public List<UserSubjectId> UpdatedSubjectIds { get; } = [];

        public Task<SaveResult<UserSubjectId>> CreateAsync(UserSubjectId subjectId, AttributeValueCollection attributes, Ct ct) =>
            inner.CreateAsync(subjectId, attributes, ct);

        public Task<GetResult<UserProfile>> GetAsync(UserSubjectId subjectId, Ct ct) => inner.GetAsync(subjectId, ct);

        public async Task<SaveResult<UserSubjectId>> UpdateAsync(
            UserSubjectId subjectId, AttributeValueCollection attributes, DataVersion expectedVersion, Ct ct)
        {
            var result = await inner.UpdateAsync(subjectId, attributes, expectedVersion, ct);
            if (result.IsSuccess)
            {
                UpdatedSubjectIds.Add(subjectId);
            }

            return result;
        }

        public Task<GetResult<UserProfile>> GetByAttributeAsync(AttributeCode code, object value, Ct ct) =>
            inner.GetByAttributeAsync(code, value, ct);

        public Task<QueryResult<UserProfile>> QueryAsync(QueryRequest<UserProfileFilter, UserProfileSortField> request, Ct ct) => inner.QueryAsync(request, ct);

        public Task<QueryResult<UserProfileAttributeProjection>> QueryAsync(
            QueryRequest<UserProfileFilter, UserProfileSortField> request, HashSet<AttributeCode> attributes, Ct ct) =>
            inner.QueryAsync(request, attributes, ct);

        public Task<IReadOnlyAttributeSchema> GetSchemaAsync(Ct ct) => inner.GetSchemaAsync(ct);
    }


    [Fact]
    public async Task Query_projection_with_a_quote_in_the_value_matches_only_that_literal_department()
    {
        var department = $"R&D \"{Guid.NewGuid():N}\"";
        var otherDepartment = $"dept-{Guid.NewGuid():N}";
        var matching = UserSubjectId.New();
        var other = UserSubjectId.New();
        _ = await CreateProfile(_profileAdmin, matching, "quoted@example.com", "Quoted Example", department, _ct);
        _ = await CreateProfile(_profileAdmin, other, "plain@example.com", "Plain Example", otherDepartment, _ct);

        var (page, _) = await QueryDepartmentPage(_profileAdmin, department, null, _ct);

        var projection = page.ShouldHaveSingleItem();
        projection.SubjectId.ShouldBe(matching);
    }
}

/// <summary>
/// Covers <see cref="UserProfilesHowToTests.ResaveAllUsers"/> against the default SCIM User schema
/// (<see cref="DefaultScimUserSchema"/>), whose unique attribute is <c>userName</c>, not <c>email</c> — the
/// schema a host following the "enable SCIM" how-to ends up with. The re-save how-to must work regardless
/// of which schema is in effect, so this proves the sort isn't tied to an attribute the default OIDC-shaped
/// schema happens to have but a SCIM-shaped one doesn't.
/// </summary>
public sealed class UserProfilesResaveWithScimSchemaHowToTests : IAsyncLifetime
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private IUserProfileAdmin _profileAdmin = null!;
    private ISchemaAdmin _schemaAdmin = null!;
    private ServiceProvider _serviceProvider = null!;

    public async ValueTask InitializeAsync()
    {
        _serviceProvider = await UsersServiceProviderFactory.CreateAsync();
        _profileAdmin = _serviceProvider.GetRequiredService<IUserProfileAdmin>();
        _schemaAdmin = _serviceProvider.GetRequiredService<ISchemaAdmin>();

        var schema = new SchemaConfiguration
        {
            SchemaId = SchemaId.UserProfile,
            Groups = [.. DefaultScimUserSchema.Groups],
            AttributeDefinitions = [.. DefaultScimUserSchema.AttributeDefinitions]
        };
        var saveResult = await _schemaAdmin.CreateAsync(schema, _ct);
        saveResult.IsSuccess.ShouldBeTrue($"Failed to create schema: {saveResult}");
    }

    public ValueTask DisposeAsync() => _serviceProvider.DisposeAsync();

    [Fact]
    public async Task Resaving_all_users_works_against_the_default_scim_user_schema()
    {
        var first = UserSubjectId.New();
        var second = UserSubjectId.New();
        var schema = await _profileAdmin.GetSchemaAsync(_ct);

        foreach (var (subjectId, userName) in new[] { (first, $"first-{Guid.NewGuid():N}"), (second, $"second-{Guid.NewGuid():N}") })
        {
            var attributes = new AttributeValueCollection(schema);
            attributes.Set(DefaultScimUserSchema.UserName.Code, userName);
            var createResult = await _profileAdmin.CreateAsync(subjectId, attributes, _ct);
            if (!createResult.IsSuccess)
            {
                throw new InvalidOperationException("A profile for this subject already exists.");
            }
        }

        var failures = await UserProfilesHowToTests.ResaveAllUsers(_profileAdmin, pageSize: 1, _ct);

        failures.ShouldBeEmpty();
        (await _profileAdmin.GetAsync(first, _ct)).Item.ShouldNotBeNull();
        (await _profileAdmin.GetAsync(second, _ct)).Item.ShouldNotBeNull();
    }
}
