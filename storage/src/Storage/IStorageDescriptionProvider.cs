// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage;

/// <summary>
/// Describes how Duende.Storage is configured in the current host, without exposing any
/// connection strings, data sources, server or database names, or credentials.
/// </summary>
public interface IStorageDescriptionProvider
{
    /// <summary>
    /// Gets the description of the current storage configuration.
    /// </summary>
    StorageDescription GetDescription();
}
