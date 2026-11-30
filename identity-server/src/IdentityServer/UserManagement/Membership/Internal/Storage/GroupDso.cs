// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal;

namespace Duende.UserManagement.Membership.Internal.Storage;

internal static class GroupDso
{
    internal static readonly EntityType EntityType = new(1503, "GroupDso");

    /// <summary>
    /// Converts a stored GroupDso of any registered version to the current version (V2).
    /// </summary>
    internal static V2 ToCurrent(IDataStorageObject dso) => dso switch
    {
        V2 v2 => v2,
        V1 v1 => new V2(v1.Id, v1.GroupId, v1.Name, v1.Description, ExternalId: null),
        _ => throw new InvalidOperationException($"Unexpected {nameof(GroupDso)} type {dso.GetType()}.")
    };

    internal sealed record V1(Guid Id, string GroupId, string Name, string? Description) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 1);
    }

    internal sealed record V2(Guid Id, string GroupId, string Name, string? Description, string? ExternalId) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 2);
    }
}
