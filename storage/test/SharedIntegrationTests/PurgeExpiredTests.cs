// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal;
using Duende.Storage.Internal.Builder;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Outbox;
using Duende.Storage.Internal.Querying;
using Duende.Storage.Internal.Querying.Fields;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Internal.Querying.Sorting;
using Duende.Storage.Internal.Pagination;
using Microsoft.Extensions.DependencyInjection;
using OutboxEventName = Duende.Storage.Internal.Outbox.OutboxEventName;
using SubscriberName = Duende.Storage.Internal.Outbox.SubscriberName;

namespace Duende.Storage.IntegrationTests;

public partial class PurgeExpiredTests
{


    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private static readonly SubscriberName WildcardSubscriberName =
        SubscriberName.Create("test-subscription");

    [Fact]
    public async Task PurgeExpired_should_remove_expired_entities()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        var entityType = TestDso.DsoVersion.EntityType;
        var ids = new List<UuidV7>();

        // Create 5 entities that will expire
        for (var i = 0; i < 5; i++)
        {
            var id = UuidV7.New();
            ids.Add(id);
            (await partitionedStorage.CreateAsync(id, new TestDso($"purge-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        // Create 2 that won't expire
        var persistId1 = UuidV7.New();
        var persistId2 = UuidV7.New();
        (await partitionedStorage.CreateAsync(persistId1, new TestDso($"persist-1-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(persistId2, new TestDso($"persist-2-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        // Advance time past expiration
        tp.Advance(TimeSpan.FromHours(2));

        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);

        purged.ShouldBeGreaterThanOrEqualTo(5);

        // Expired entities should be gone
        foreach (var id in ids)
        {
            (await partitionedStorage.TryReadAsync(entityType, id, _ct)).Found.ShouldBeFalse();
        }

        // Persistent entities should remain
        (await partitionedStorage.TryReadAsync(entityType, persistId1, _ct)).Found.ShouldBeTrue();
        (await partitionedStorage.TryReadAsync(entityType, persistId2, _ct)).Found.ShouldBeTrue();
    }

    [Fact]
    public async Task PurgeExpired_with_no_expired_records_should_return_zero()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        // Create an entity that won't expire
        (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"alive-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);

        purged.ShouldBe(0);
    }

    [Fact]
    public async Task PurgeExpired_single_batch_should_respect_size()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        var entityType = TestDso.DsoVersion.EntityType;

        // Create 10 entities that will expire
        var ids = new List<UuidV7>();
        for (var i = 0; i < 10; i++)
        {
            var id = UuidV7.New();
            ids.Add(id);
            (await partitionedStorage.CreateAsync(id, new TestDso($"multi-batch-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        tp.Advance(TimeSpan.FromHours(2));

        // PurgeExpired only processes a single batch — with batchSize 3, it should purge at most 3
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 3, _ct);
        purged.ShouldBeLessThanOrEqualTo(3);
        purged.ShouldBeGreaterThan(0);

        // Iterate until all expired entities are purged (simulating what the job does)
        var totalPurged = purged;
        while (purged > 0)
        {
            purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 3, _ct);
            totalPurged += purged;
        }

        totalPurged.ShouldBeGreaterThanOrEqualTo(10);

        // All expired entities should be gone
        foreach (var id in ids)
        {
            (await partitionedStorage.TryReadAsync(entityType, id, _ct)).Found.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task PurgeExpired_should_also_remove_links()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;
        var queryStorage = fixture.PartitionedStorage;

        var leftId = UuidV7.New();
        var rightId = UuidV7.New();

        var testLink = new LinkDefinition
        {
            Left = TestDso.DsoVersion.EntityType,
            Right = TestDso2.DsoVersion.EntityType,
            Link = LinkTypeRegistry.MembershipRole
        };

        // Create two entities and link them; left expires in 1 hour
        (await partitionedStorage.CreateAsync(leftId, new TestDso($"left-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(rightId, new TestDso2($"right-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.LinkAsync(testLink, leftId, rightId, [], _ct)).ShouldBe(LinkResult.Success);

        // Verify the link exists
        var query = LinkQuery.From(TestDso2.DsoVersion.EntityType)
            .Join(testLink)
            .Where(TestDso.DsoVersion.EntityType, leftId)
            .Build();
        var before = await queryStorage.QueryLinksAsync(query, DataRange.FromPage(1, 100), _ct);
        before.Items.Count.ShouldBe(1);

        // Advance past expiration and purge
        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(1);

        // Left entity gone
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, leftId, _ct)).Found.ShouldBeFalse();

        // Link should be gone too
        var after = await queryStorage.QueryLinksAsync(query, DataRange.FromPage(1, 100), _ct);
        after.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task PurgeExpired_should_not_delete_entity_whose_ttl_was_extended()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();

        // Create entity that expires in 1 hour
        (await partitionedStorage.CreateAsync(id, new TestDso($"ttl-race-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);

        // Advance past expiry
        tp.Advance(TimeSpan.FromHours(2));

        // Extend the entity's TTL before purge runs
        var entityType = TestDso.DsoVersion.EntityType;
        var version = (await partitionedStorage.TryReadAsync(entityType, id, _ct)).Version.ShouldNotBeNull();
        (await partitionedStorage.UpdateAsync(id, new TestDso($"ttl-extended-{Guid.NewGuid()}"), version, [], [],
            Expiration.InRelative(TimeSpan.FromHours(5)), [], _ct)).ShouldBe(UpdateResult.Success);

        // PurgeExpired should skip this entity because expires_at is now in the future
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBe(0);

        // Entity should still exist
        (await partitionedStorage.TryReadAsync(entityType, id, _ct)).Found.ShouldBeTrue();
    }

    [Fact]
    public async Task PurgeExpired_should_not_delete_links_for_entity_whose_ttl_was_extended()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;
        var queryStorage = fixture.PartitionedStorage;

        var leftId = UuidV7.New();
        var rightId = UuidV7.New();

        var testLink = new LinkDefinition
        {
            Left = TestDso.DsoVersion.EntityType,
            Right = TestDso2.DsoVersion.EntityType,
            Link = LinkTypeRegistry.MembershipRole
        };

        // Create two entities and link them; left expires in 1 hour
        (await partitionedStorage.CreateAsync(leftId, new TestDso($"left-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(rightId, new TestDso2($"right-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.LinkAsync(testLink, leftId, rightId, [], _ct)).ShouldBe(LinkResult.Success);

        // Advance past expiry
        tp.Advance(TimeSpan.FromHours(2));

        // Extend the left entity's TTL before purge runs
        var version = (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, leftId, _ct)).Version.ShouldNotBeNull();
        (await partitionedStorage.UpdateAsync(leftId, new TestDso($"extended-{Guid.NewGuid()}"), version, [], [],
            Expiration.InRelative(TimeSpan.FromHours(5)), [], _ct)).ShouldBe(UpdateResult.Success);

        // PurgeExpired should skip this entity — TTL was extended
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBe(0);

        // Left entity should still exist
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, leftId, _ct)).Found.ShouldBeTrue();

        // Link should still exist
        var query = LinkQuery.From(TestDso2.DsoVersion.EntityType)
            .Join(testLink)
            .Where(TestDso.DsoVersion.EntityType, leftId)
            .Build();
        var after = await queryStorage.QueryLinksAsync(query, DataRange.FromPage(1, 100), _ct);
        after.Items.Count.ShouldBe(1);
    }

    [Fact]
    public async Task PurgeExpired_should_write_EntityExpired_outbox_events_when_subscription_matches()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp, [new WildcardTestSubscription()]);
        var partitionedStorage = fixture.PartitionedStorage;

        var entityType = TestDso.DsoVersion.EntityType;
        var ids = new List<UuidV7>();

        for (var i = 0; i < 3; i++)
        {
            var id = UuidV7.New();
            ids.Add(id);
            (await partitionedStorage.CreateAsync(id, new TestDso($"outbox-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(3);

        var page = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(WildcardSubscriberName, 100, _ct);
        page.Events.Count.ShouldBe(3);

        foreach (var id in ids)
        {
            var matching = page.Events.Where(e => e.SubjectId == UuidV7.From(id.Value)).ToList();
            matching.Count.ShouldBe(1);
            var evt = matching[0];
            evt.EventName.ShouldBe(OutboxEventName.EntityExpired);
            evt.EntityTypeId.ShouldBe((int)entityType.Id);
            evt.Payload.ShouldNotBeNullOrEmpty();
            (evt.Dso is TestDso).ShouldBeTrue();

            // Entity should be deleted
            (await partitionedStorage.TryReadAsync(entityType, id, _ct)).Found.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task PurgeExpired_should_not_write_outbox_events_when_outbox_disabled()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        // Use default CreateServiceProvider (no outbox) — outbox is disabled by default
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 0; i < 3; i++)
        {
            (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"no-outbox-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(3);

        var page = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(WildcardSubscriberName, 100, _ct);
        page.Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task PurgeExpired_should_only_write_outbox_events_for_matching_entity_types()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        var testDsoTypeId = (int)TestDso.DsoVersion.EntityType.Id;
        await using var fixture = await CreateProviderAsync(tp,
            [new TypeFilteredTestSubscription("typed-sub", [testDsoTypeId])]);
        var partitionedStorage = fixture.PartitionedStorage;

        // Create entities of both types with expiration
        var testDsoId = UuidV7.New();
        var testDso2Id = UuidV7.New();
        (await partitionedStorage.CreateAsync(testDsoId, new TestDso($"typed-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(testDso2Id, new TestDso2($"typed2-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(2);

        // Both entities should be deleted
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, testDsoId, _ct)).Found.ShouldBeFalse();
        (await partitionedStorage.TryReadAsync(TestDso2.DsoVersion.EntityType, testDso2Id, _ct)).Found.ShouldBeFalse();

        // Outbox should only have events for TestDso, not TestDso2
        var page = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(SubscriberName.Create("typed-sub"), 100, _ct);
        page.Events.Count.ShouldBe(1);
        page.Events[0].EntityTypeId.ShouldBe(testDsoTypeId);
        page.Events[0].SubjectId.ShouldBe(UuidV7.From(testDsoId.Value));
    }

    [Fact]
    public async Task PurgeExpired_should_not_write_outbox_events_when_no_subscriptions()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        // Outbox enabled but NO subscriptions
        await using var fixture = await CreateProviderAsync(tp, []);
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 0; i < 2; i++)
        {
            (await partitionedStorage.CreateAsync(UuidV7.New(), new TestDso($"no-sub-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(2);

        var page = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(WildcardSubscriberName, 100, _ct);
        page.Events.ShouldBeEmpty();
    }

    [Fact]
    public async Task PurgeExpired_should_fanout_to_multiple_subscriptions()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp,
            [new NamedTestSubscription("sub-a"), new NamedTestSubscription("sub-b")]);
        var partitionedStorage = fixture.PartitionedStorage;

        for (var i = 0; i < 2; i++)
        {
            var id = UuidV7.New();
            (await partitionedStorage.CreateAsync(id, new TestDso($"fanout-{i}-{Guid.NewGuid()}"), [], [],
                Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        }

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(2);

        var pageA = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(SubscriberName.Create("sub-a"), 100, _ct);
        var pageB = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(SubscriberName.Create("sub-b"), 100, _ct);
        var allEvents = pageA.Events.Concat(pageB.Events).ToList();
        allEvents.Count.ShouldBe(4); // 2 entities × 2 subscriptions

        // Each subscription should appear exactly twice
        var subACounts = allEvents.Count(e => e.SubscriberName == SubscriberName.Create("sub-a"));
        var subBCounts = allEvents.Count(e => e.SubscriberName == SubscriberName.Create("sub-b"));
        subACounts.ShouldBe(2);
        subBCounts.ShouldBe(2);

        // Each message should have a unique MessageId
        allEvents.Select(e => e.MessageId).Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task PurgeExpired_should_share_EventId_across_subscriptions_for_same_entity()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp,
            [new NamedTestSubscription("sub-x"), new NamedTestSubscription("sub-y")]);
        var partitionedStorage = fixture.PartitionedStorage;

        var id1 = UuidV7.New();
        var id2 = UuidV7.New();
        (await partitionedStorage.CreateAsync(id1, new TestDso($"eid-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(id2, new TestDso($"eid-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(2);

        var pageX = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(SubscriberName.Create("sub-x"), 100, _ct);
        var pageY = await fixture.DefaultCrossPartitionStorage.GetOutboxEventsForSubscriptionAsync(SubscriberName.Create("sub-y"), 100, _ct);
        var allEvents = pageX.Events.Concat(pageY.Events).ToList();
        allEvents.Count.ShouldBe(4); // 2 entities × 2 subscriptions

        // Group events by subject (entity) — each entity's events should share the same EventId
        var bySubject = allEvents.GroupBy(e => e.SubjectId).ToList();
        bySubject.Count.ShouldBe(2);
        foreach (var group in bySubject)
        {
            var eventIds = group.Select(e => e.EventId).Distinct().ToList();
            eventIds.Count.ShouldBe(1, $"All subscription rows for subject {group.Key} should share the same EventId");
        }

        // The two entities should have different EventIds
        var allEventIds = bySubject.Select(g => g.First().EventId).Distinct().ToList();
        allEventIds.Count.ShouldBe(2, "Different entities should have different EventIds");

        // MessageIds must all be unique
        allEvents.Select(e => e.MessageId).Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task PurgeExpired_should_only_remove_links_for_the_expired_entity_type_when_types_share_a_uuid()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;
        var queryStorage = fixture.PartitionedStorage;

        // Both entities share the same UUID in the same pool, but have different entity types.
        var sharedId = UuidV7.New();
        var testDsoPartnerId = UuidV7.New();
        var testDso2PartnerId = UuidV7.New();

        var linkFromTestDso = TestLinkData.TestLink; // Left: TestDso, Right: TestDso2
        var linkFromTestDso2 = TestLinkData.TestLink2; // Left: TestDso2, Right: TestDso

        // sharedId as TestDso expires in 1 hour.
        (await partitionedStorage.CreateAsync(sharedId, new TestDso($"shared-dso1-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        // sharedId as TestDso2 never expires.
        (await partitionedStorage.CreateAsync(sharedId, new TestDso2($"shared-dso2-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        (await partitionedStorage.CreateAsync(testDsoPartnerId, new TestDso($"partner-dso-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(testDso2PartnerId, new TestDso2($"partner-dso2-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);

        // Link where sharedId participates as TestDso (left side) — should be removed by the purge.
        (await partitionedStorage.LinkAsync(linkFromTestDso, sharedId, testDso2PartnerId, [], _ct)).ShouldBe(LinkResult.Success);
        // Link where sharedId participates as TestDso2 (left side) — must survive the purge.
        (await partitionedStorage.LinkAsync(linkFromTestDso2, sharedId, testDsoPartnerId, [], _ct)).ShouldBe(LinkResult.Success);
        // Link where sharedId participates as TestDso (right side) — should be removed by the purge.
        (await partitionedStorage.LinkAsync(linkFromTestDso2, testDso2PartnerId, sharedId, [], _ct)).ShouldBe(LinkResult.Success);
        // Link where sharedId participates as TestDso2 (right side) — must survive the purge.
        (await partitionedStorage.LinkAsync(linkFromTestDso, testDsoPartnerId, sharedId, [], _ct)).ShouldBe(LinkResult.Success);

        var queryForExpiredSide = LinkQuery.From(TestDso2.DsoVersion.EntityType)
            .Join(linkFromTestDso)
            .Where(TestDso.DsoVersion.EntityType, sharedId)
            .Build();
        var queryForSurvivingSide = LinkQuery.From(TestDso.DsoVersion.EntityType)
            .Join(linkFromTestDso2)
            .Where(TestDso2.DsoVersion.EntityType, sharedId)
            .Build();
        var queryForExpiredRightSide = LinkQuery.From(TestDso2.DsoVersion.EntityType)
            .Join(linkFromTestDso2)
            .Where(TestDso.DsoVersion.EntityType, sharedId)
            .Build();
        var queryForSurvivingRightSide = LinkQuery.From(TestDso.DsoVersion.EntityType)
            .Join(linkFromTestDso)
            .Where(TestDso2.DsoVersion.EntityType, sharedId)
            .Build();

        (await queryStorage.QueryLinksAsync(queryForExpiredSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);
        (await queryStorage.QueryLinksAsync(queryForSurvivingSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);
        (await queryStorage.QueryLinksAsync(queryForExpiredRightSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);
        (await queryStorage.QueryLinksAsync(queryForSurvivingRightSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);

        // Advance past expiration and purge.
        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(1);

        // The TestDso entity with the shared id is gone; the TestDso2 entity with the same id remains.
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, sharedId, _ct)).Found.ShouldBeFalse();
        (await partitionedStorage.TryReadAsync(TestDso2.DsoVersion.EntityType, sharedId, _ct)).Found.ShouldBeTrue();

        // The links where sharedId was the expired TestDso entity are gone.
        (await queryStorage.QueryLinksAsync(queryForExpiredSide, DataRange.FromPage(1, 100), _ct)).Items.ShouldBeEmpty();
        (await queryStorage.QueryLinksAsync(queryForExpiredRightSide, DataRange.FromPage(1, 100), _ct)).Items.ShouldBeEmpty();
        // The links where sharedId is the still-alive TestDso2 entity remain, on either side.
        (await queryStorage.QueryLinksAsync(queryForSurvivingSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);
        (await queryStorage.QueryLinksAsync(queryForSurvivingRightSide, DataRange.FromPage(1, 100), _ct)).Items.Count.ShouldBe(1);

        // Recreate the TestDso entity with the same id: an orphaned link row would become reachable again.
        (await partitionedStorage.CreateAsync(sharedId, new TestDso($"recreated-dso1-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await queryStorage.QueryLinksAsync(queryForExpiredSide, DataRange.FromPage(1, 100), _ct)).Items.ShouldBeEmpty();
        (await queryStorage.QueryLinksAsync(queryForExpiredRightSide, DataRange.FromPage(1, 100), _ct)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task PurgeExpired_should_remove_keys_and_search_values_so_key_can_be_reused()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;

        var id = UuidV7.New();
        var key = new TestJsonKeyDsk($"purge-expiry-key-{Guid.NewGuid()}");
        var searchFieldsBuilder = new SearchFieldsBuilder();
        _ = searchFieldsBuilder.Add(new StringField("tag"), "purge-expiry-searchable");
        var searchFields = searchFieldsBuilder.Build();

        (await partitionedStorage.CreateAsync(id, new TestDso($"keyed-{Guid.NewGuid()}"),
            [DataStorageKey.Create(key)], searchFields, Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct))
            .ShouldBe(CreateResult.Success);

        // Sanity check: the key and search field resolve before expiry.
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, DataStorageKey.Create(key), _ct)).Found.ShouldBeTrue();
        var filter = new StringField("tag").Equals("purge-expiry-searchable");
        (await partitionedStorage.QueryAsync(TestDso.DsoVersion.EntityType, filter, SortParameter.Empty, DataRange.FromPage(1, 100), _ct))
            .Items.Count.ShouldBe(1);

        tp.Advance(TimeSpan.FromHours(2));
        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(1);

        // Entity gone.
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, id, _ct)).Found.ShouldBeFalse();
        // Key lookup no longer resolves.
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, DataStorageKey.Create(key), _ct)).Found.ShouldBeFalse();
        // Search filter no longer matches.
        (await partitionedStorage.QueryAsync(TestDso.DsoVersion.EntityType, filter, SortParameter.Empty, DataRange.FromPage(1, 100), _ct))
            .Items.ShouldBeEmpty();

        // Recreate the same id without search fields: orphaned search values would make the filter match again.
        (await partitionedStorage.CreateAsync(id, new TestDso($"recreated-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.QueryAsync(TestDso.DsoVersion.EntityType, filter, SortParameter.Empty, DataRange.FromPage(1, 100), _ct))
            .Items.ShouldBeEmpty();

        // The key can be reused by a new entity — proves the entity_keys row is gone, not just orphaned.
        var newId = UuidV7.New();
        (await partitionedStorage.CreateAsync(newId, new TestDso($"reused-key-{Guid.NewGuid()}"),
            [DataStorageKey.Create(key)], [], Expiration.NoExpiration, [], _ct))
            .ShouldBe(CreateResult.Success);
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, DataStorageKey.Create(key), _ct)).Found.ShouldBeTrue();
    }

    private async Task<IStorageFixture> CreateProviderAsync(FakeTimeProvider tp) =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            _ = services.AddSingleton(tp);
            _ = services.AddSingleton<TimeProvider>(tp);
            services.AddDsoRegistration<TestDso>();
            services.AddDsoRegistration<TestDso2>();
        });

    [Fact]
    public async Task PurgeExpired_overrides_Restrict_and_removes_expired_right_side_entity_and_its_linksAsync()
    {
        var tp = new FakeTimeProvider(new DateTimeOffset(2025, 6, 1, 0, 0, 0, TimeSpan.Zero));
        await using var fixture = await CreateProviderAsync(tp);
        var partitionedStorage = fixture.PartitionedStorage;
        var queryStorage = fixture.PartitionedStorage;

        var leftId = UuidV7.New();
        var rightId = UuidV7.New();

        (await partitionedStorage.CreateAsync(leftId, new TestDso($"left-{Guid.NewGuid()}"), [], [],
            Expiration.NoExpiration, [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.CreateAsync(rightId, new TestDso2($"right-{Guid.NewGuid()}"), [], [],
            Expiration.InRelative(TimeSpan.FromHours(1)), [], _ct)).ShouldBe(CreateResult.Success);
        (await partitionedStorage.LinkAsync(TestLinkData.TestLinkRestrict, leftId, rightId, [], _ct)).ShouldBe(LinkResult.Success);

        tp.Advance(TimeSpan.FromHours(2));

        var purged = await fixture.DefaultCrossPartitionStorage.PurgeExpiredAsync(batchSize: 100, _ct);
        purged.ShouldBeGreaterThanOrEqualTo(1);

        // The expired right-side entity is gone even though it was still Restrict-linked: purge overrides Restrict.
        (await partitionedStorage.TryReadAsync(TestDso2.DsoVersion.EntityType, rightId, _ct)).Found.ShouldBeFalse();

        // This query-based check can't independently prove the link row itself was cleaned up:
        // QueryLinksAsync joins entities, so once the right entity is gone (asserted above) it
        // reports no results regardless of whether a dangling entity_links row happens to survive.
        // entity_links has NO ACTION FKs to entities on both sides, which makes a dangling row
        // structurally impossible once an endpoint is deleted — that invariant is independently
        // proven with a raw (non-join) entity_links row count in StoreLinkConcurrencyTests and
        // StoreLinkDeadlockStressTests, via the migration fixture's raw-SQL access that this
        // fixture (IStorageFixture, built through FixtureFactory) doesn't expose. This assertion
        // instead documents the behaviour actually observable through the public query path: a
        // consumer never sees a link to a purged entity.
        var query = LinkQuery.From(TestDso2.DsoVersion.EntityType)
            .Join(TestLinkData.TestLinkRestrict)
            .Where(TestDso.DsoVersion.EntityType, leftId)
            .Build();
        var after = await queryStorage.QueryLinksAsync(query, DataRange.FromPage(1, 100), _ct);
        after.Items.ShouldBeEmpty();

        // The left entity (not expired) is untouched.
        (await partitionedStorage.TryReadAsync(TestDso.DsoVersion.EntityType, leftId, _ct)).Found.ShouldBeTrue();
    }

    private async Task<IStorageFixture> CreateProviderAsync(FakeTimeProvider tp, IOutboxSubscription[] subscriptions) =>
        await FixtureFactory.CreateAsync(_ct, services =>
        {
            _ = services.AddSingleton(tp);
            _ = services.AddSingleton<TimeProvider>(tp);
            foreach (var subscription in subscriptions)
            {
                _ = services.AddSingleton(subscription);
            }
            services.AddDsoRegistration<TestDso>();
            services.AddDsoRegistration<TestDso2>();
        });

    /// <summary>
    /// Wildcard subscription that matches all entity types and event names.
    /// </summary>
    private sealed class WildcardTestSubscription : IOutboxSubscription
    {
        public SubscriberName SubscriberName => SubscriberName.Create("test-subscription");
        public bool IsEnabled => true;
        public IReadOnlySet<OutboxEventName> EventNames => new HashSet<OutboxEventName>();
        public IReadOnlySet<int> EntityTypeIds => new HashSet<int>();
    }

    /// <summary>
    /// Named wildcard subscription for multi-subscription fanout tests.
    /// </summary>
    private sealed class NamedTestSubscription(string name) : IOutboxSubscription
    {
        public SubscriberName SubscriberName => SubscriberName.Create(name);
        public bool IsEnabled => true;
        public IReadOnlySet<OutboxEventName> EventNames => new HashSet<OutboxEventName>();
        public IReadOnlySet<int> EntityTypeIds => new HashSet<int>();
    }

    /// <summary>
    /// Subscription filtered to specific entity type IDs.
    /// </summary>
    private sealed class TypeFilteredTestSubscription(string name, int[] entityTypeIds) : IOutboxSubscription
    {
        public SubscriberName SubscriberName => SubscriberName.Create(name);
        public bool IsEnabled => true;
        public IReadOnlySet<OutboxEventName> EventNames => new HashSet<OutboxEventName>();
        public IReadOnlySet<int> EntityTypeIds => new HashSet<int>(entityTypeIds);
    }
}
