// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.Storage.Internal;

namespace Duende.Spaces.Internal.Storage;

internal sealed record SpaceMatchPatternDskV1 : IDataStorageKey
{
    private SpaceMatchPatternDskV1(string? origin, string? path)
    {
        Origin = origin;
        Path = path;
    }

    public static DataStorageKeyVersion DskVersion { get; } =
        new(new DataStorageKeyType(200_001u, "SpaceMatchPattern"), 1);

    [CaseInsensitive]
    public string? Origin { get; }
    [CaseInsensitive]
    public string? Path { get; }

    public static SpaceMatchPatternDskV1 Create(string? origin, string? path) =>
        new(origin, path);
}
