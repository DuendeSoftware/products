// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Reflection;

namespace Duende.Storage.Internal;

internal sealed class StorageDescriptionProvider(StorageInstanceRouter storageInstanceRouter) : IStorageDescriptionProvider
{
    private static readonly string Version = GetInformationalVersion(typeof(StorageDescriptionProvider).Assembly);

    public StorageDescription GetDescription() => new(Version, storageInstanceRouter.DescribeInstances());

    internal static string GetInformationalVersion(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? assembly.GetName().Version?.ToString()
        ?? "Unknown";
}
