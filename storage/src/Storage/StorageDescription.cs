// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage;

/// <summary>
/// Describes the Duende.Storage configuration of the current host.
/// </summary>
/// <param name="Version">The informational version of the Duende.Storage assembly.</param>
/// <param name="Instances">
/// Each configured storage instance, in the order it was registered.
/// </param>
public sealed record StorageDescription(
    string Version,
    IReadOnlyList<StorageInstanceDescription> Instances);
