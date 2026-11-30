// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.Storage.Internal;

internal class StorageInstanceRouter : IStorageInstanceRouter
{
    private readonly Dictionary<DataCategoryName, StorageInstanceId> _mappings = new();
    private readonly HashSet<StorageInstanceId> _registeredInstanceSet = new();
    private readonly List<StorageInstanceId> _registeredInstances = new();
    private readonly Dictionary<StorageInstanceId, (string Engine, string EngineVersion)> _engineInfo = new();

    public void AddMapping(DataCategoryName dataCategory, StorageInstanceId storageInstanceId)
    {
        if (!_mappings.TryAdd(dataCategory, storageInstanceId))
        {
            throw new InvalidOperationException(
                $"Data category '{dataCategory}' cannot be mapped to {storageInstanceId} because it is already mapped to instance {_mappings[dataCategory]}");
        }
    }

    public StorageInstanceId Resolve(DataCategoryName dataCategory)
    {
        if (!_mappings.TryGetValue(dataCategory, out var storageInstanceId))
        {
            storageInstanceId = StorageInstanceId.Default;
        }

        return storageInstanceId;
    }

    public void RegisterInstance(StorageInstanceId storageInstanceId)
    {
        if (_registeredInstanceSet.Add(storageInstanceId))
        {
            _registeredInstances.Add(storageInstanceId);
        }
    }

    public IReadOnlyCollection<StorageInstanceId> GetAll() => _registeredInstances.ToArray();

    /// <summary>
    /// Records the engine name and engine package version for a registered storage instance.
    /// Calling this more than once for the same instance overwrites the previously recorded info.
    /// </summary>
    internal void SetEngineInfo(StorageInstanceId storageInstanceId, string engine, string engineVersion) =>
        _engineInfo[storageInstanceId] = (engine, engineVersion);

    /// <summary>
    /// Builds the host-facing description of the currently registered storage instances, in
    /// registration order, each with its data categories in mapping (registration) order.
    /// </summary>
    internal IReadOnlyList<StorageInstanceDescription> DescribeInstances()
    {
        var result = new List<StorageInstanceDescription>(_registeredInstances.Count);
        foreach (var instanceId in _registeredInstances)
        {
            var categories = new List<DataCategoryName>();
            foreach (var (category, mappedInstanceId) in _mappings)
            {
                if (mappedInstanceId == instanceId)
                {
                    categories.Add(category);
                }
            }

            var (engine, engineVersion) = _engineInfo.TryGetValue(instanceId, out var info)
                ? info
                : ("Unknown", "Unknown");

            result.Add(new StorageInstanceDescription(instanceId, engine, engineVersion, categories));
        }

        return result;
    }
}
