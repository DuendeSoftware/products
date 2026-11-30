// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage;

/// <summary>
/// Describes a single configured storage instance.
/// </summary>
/// <param name="Id">The identifier of the storage instance.</param>
/// <param name="Engine">
/// The display name of the storage engine backing this instance (for example "Sqlite",
/// "PostgreSql", "MsSql", or "Oracle"), as supplied by the engine package.
/// </param>
/// <param name="EngineVersion">
/// The informational version of the engine package's assembly (e.g. Duende.Storage.PostgreSql).
/// </param>
/// <param name="DataCategories">
/// The data categories explicitly mapped to this instance via
/// <see cref="Internal.IStorageInstanceRouter.AddMapping(DataCategoryName, StorageInstanceId)"/>,
/// in the order they were mapped. The instance with id <c>default</c> additionally receives any
/// category that has no explicit mapping.
/// </param>
public sealed record StorageInstanceDescription(
    StorageInstanceId Id,
    string Engine,
    string EngineVersion,
    IReadOnlyList<DataCategoryName> DataCategories);
