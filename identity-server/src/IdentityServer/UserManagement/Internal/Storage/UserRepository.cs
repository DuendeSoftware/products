// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;

namespace Duende.UserManagement.Internal.Storage;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class UserRepository(IPartitionedStorageFactory partitionedStorageFactory)
{
    private const int BulkReadChunkSize = 1_000;

    internal enum Keys
    {
        SubjectId = 1
    }

    internal async Task<CreateResult> CreateAsync(UserSubjectId subjectId, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var id = UuidV7.New();
        return await partitionedStorage.CreateAsync(
            id,
            new UserDso.V2(id.Value, subjectId.Value, [], IsActive: true),
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId))],
            [],
            Expiration.NoExpiration,
            [],
            ct);
    }

    internal async Task<(UserDso.V2 User, int Version)?> TryReadAsync(UserSubjectId subjectId, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await partitionedStorage.TryReadAsync(UserDso.EntityType, DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)), ct);
        return result.Found ? (UserDso.ToCurrent(result.Dso), result.Version.Value) : null;
    }

    internal async Task<UpdateResult> UpdateAsync(UserDso.V2 user, int expectedVersion, Ct ct) =>
        await (await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct)).UpdateAsync(
            UuidV7.From(user.Id),
            user,
            expectedVersion,
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(UserSubjectId.Load(user.SubjectId)))],
            [],
            expiration: Expiration.NoExpiration,
            [],
            ct);

    internal static CreateOperation CreateBatchOperation(UserSubjectId subjectId, IReadOnlyList<UserDso.AspectRef> aspects, bool isActive = true)
    {
        var id = UuidV7.New();
        return CreateBatchOperation(id, subjectId, aspects, isActive);
    }

    internal static CreateOperation CreateBatchOperation(UuidV7 id, UserSubjectId subjectId, IReadOnlyList<UserDso.AspectRef> aspects, bool isActive = true) =>
        CreateOperation.For(
            id,
            new UserDso.V2(id.Value, subjectId.Value, aspects, isActive),
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId))],
            [],
            Expiration.NoExpiration);

    internal static UpdateOperation UpdateBatchOperation(UserDso.V2 user, int expectedVersion) =>
        UpdateOperation.For(
            UuidV7.From(user.Id),
            user,
            expectedVersion,
            [DataStorageKey.Create(UserSubjectIdDskV1.Create(UserSubjectId.Load(user.SubjectId)))],
            [],
            Expiration.NoExpiration);

    internal async Task<long> GetCountAsync(Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        return await partitionedStorage.CountAsync(UserDso.EntityType, null, ct);
    }

    internal static DeleteOperation DeleteBatchOperation(UserSubjectId subjectId) =>
        DeleteOperation.ByKey(UserDso.EntityType, DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)));

    /// <summary>
    /// Resolves a list of <see cref="UserSubjectId"/> values to their UserDso UUIDs.
    /// Returns a dictionary of successfully resolved mappings and a list of subject IDs
    /// that could not be found.
    /// </summary>
    internal async Task<(Dictionary<UserSubjectId, UuidV7> Resolved, List<UserSubjectId> NotFound)>
        ResolveUserUuidsAsync(IReadOnlyList<UserSubjectId> subjectIds, Ct ct)
    {
        var partitionedStorage = await partitionedStorageFactory.GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var subjectIdByKey = subjectIds
            .Distinct()
            .ToDictionary(subjectId => DataStorageKey.Create(UserSubjectIdDskV1.Create(subjectId)));
        var resolved = new Dictionary<UserSubjectId, UuidV7>(subjectIdByKey.Count);
        var notFound = new List<UserSubjectId>();

        foreach (var keys in subjectIdByKey.Keys.Chunk(BulkReadChunkSize))
        {
            var found = await partitionedStorage.TryReadManyAsync(
                UserDso.EntityType,
                keys.ToHashSet(),
                maximum: BulkReadChunkSize,
                ct);

            foreach (var key in keys)
            {
                if (found.TryGetValue(key, out var result))
                {
                    resolved[subjectIdByKey[key]] = UuidV7.From(result.Id!.Value);
                }
                else
                {
                    notFound.Add(subjectIdByKey[key]);
                }
            }
        }

        return (resolved, notFound);
    }

    internal static UserDso.V2 AddOrUpdateAspectRef(UserDso.V2 user, UserDso.AspectRef aspectRef)
    {
        var aspects = new List<UserDso.AspectRef>(user.Aspects.Count + 1);
        var updated = false;

        foreach (var existing in user.Aspects)
        {
            if (existing.AspectEntityTypeId == aspectRef.AspectEntityTypeId)
            {
                aspects.Add(aspectRef);
                updated = true;
            }
            else
            {
                aspects.Add(existing);
            }
        }

        if (!updated)
        {
            aspects.Add(aspectRef);
        }

        return user with { Aspects = aspects };
    }
}
