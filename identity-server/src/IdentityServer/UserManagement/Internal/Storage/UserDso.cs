// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal;

namespace Duende.UserManagement.Internal.Storage;

internal static class UserDso
{
    internal static readonly EntityType EntityType = new(900, "UserDso");

    /// <summary>
    /// Converts a stored UserDso of any registered version to the current version (V2).
    /// V1 users have no active flag and convert to active.
    /// </summary>
    internal static V2 ToCurrent(IDataStorageObject dso) => dso switch
    {
        V2 v2 => v2,
        V1 v1 => new V2(v1.Id, v1.SubjectId, v1.Aspects, IsActive: true),
        _ => throw new InvalidOperationException($"Unexpected {nameof(UserDso)} type {dso.GetType()}.")
    };

    internal sealed record V1(
        Guid Id,
        string SubjectId,
        IReadOnlyList<AspectRef> Aspects) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 1);
    }

    internal sealed record V2(
        Guid Id,
        string SubjectId,
        IReadOnlyList<AspectRef> Aspects,
        bool IsActive) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 2);
    }

    internal sealed record AspectRef(Guid Id, int Version, uint AspectEntityTypeId);
}
