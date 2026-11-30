// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Storage.Internal;

namespace Duende.UserManagement.Profiles.Internal.Storage;

internal static class UserProfileDso
{
    internal static readonly EntityType EntityType = new(1500, "UserProfileDso");

    /// <summary>
    /// Converts a stored UserProfileDso of any registered version to the current version (V2).
    /// </summary>
    internal static V2 ToCurrent(IDataStorageObject dso) => dso switch
    {
        V2 v2 => v2,
        V1 v1 => new V2(v1.Id, v1.SubjectId, v1.Attributes, IsActive: true),
        _ => throw new InvalidOperationException($"Unexpected {nameof(UserProfileDso)} type {dso.GetType()}.")
    };

    internal sealed record V1(Guid Id, string SubjectId, IReadOnlyList<AttributeValueDso.V1> Attributes) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 1);
    }

    internal sealed record V2(Guid Id, string SubjectId, IReadOnlyList<AttributeValueDso.V1> Attributes, bool IsActive) : IDataStorageObject
    {
        public static DataStorageObjectVersion DsoVersion { get; } = new(EntityType, 2);
    }
}
