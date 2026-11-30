// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Spaces.Internal.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.Spaces;

/// <summary>
/// Exercises the origin/path consistency checks that <c>SpaceRepository.OriginField</c> and
/// <c>OriginWithPathField</c> back: an origin must not be registered both with a path and without a
/// path across different spaces, and a newly created origin must be immediately queryable as claimed.
/// </summary>
public sealed class SpaceOriginConsistencyTests : IAsyncLifetime
{
    private ServiceProvider _services = null!;
    private ISpaceAdmin _admin = null!;
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var sc = new ServiceCollection();
        sc.AddLogging();
        sc.AddIdentityServerBuilder().AddSpaces(_ => { });
        TestSpacesLicense.RegisterEntitled(sc);
        sc.AddStorageInternal(b => b.AddSqliteInMemory());
        _services = sc.BuildServiceProvider();

        var storageInstanceSchema = _services.GetRequiredService<IStorageInstanceSchema>();
        await storageInstanceSchema.MigrateAsync(_ct);

        _admin = _services.GetRequiredService<ISpaceAdmin>();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task A_bare_origin_space_cannot_be_created_once_the_same_origin_is_registered_with_a_path()
    {
        // Space A claims "https://conflict.example.com" together with a path.
        var first = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space A",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://conflict.example.com", Path = "/a" }]
            },
            _ct);
        first.IsSuccess.ShouldBeTrue();

        // Space B tries to claim the SAME origin, bare (no path). SpaceAdmin's
        // CheckOriginPathConsistencyAsync should reject this: an origin must not be registered both
        // with a path and without a path across different spaces (see the (Origin, null) branch of
        // CheckOriginPathConsistencyAsync, which queries IsOriginUsedWithPathByAnotherSpaceAsync, backed
        // by OriginWithPathField).
        var second = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space B",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://conflict.example.com" }]
            },
            _ct);

        second.IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public async Task Is_origin_claimed_returns_true_right_after_the_origin_is_created()
    {
        var created = await _admin.CreateAsync(
            new CreateSpace
            {
                Name = "Space C",
                MatchPatterns = [new SpaceMatchPattern { Origin = "https://claimed.example.com" }]
            },
            _ct);
        created.IsSuccess.ShouldBeTrue();

        var repository = _services.GetRequiredService<SpaceRepository>();
        var claimed = await repository.IsOriginClaimedAsync("https://claimed.example.com", _ct);

        claimed.ShouldBeTrue();
    }
}
