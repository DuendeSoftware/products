// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;

/// <summary>
/// Reports how Duende.Storage is configured in this host, when a storage instance has been
/// registered. Writes nothing when no <see cref="IStorageDescriptionProvider"/> is available.
/// Never writes connection strings or other storage credentials; only what
/// <see cref="IStorageDescriptionProvider"/> itself exposes.
/// </summary>
internal class StorageDiagnosticEntry(IServiceProvider serviceProvider) : IDiagnosticEntry
{
    public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
    {
        var provider = serviceProvider.GetService<IStorageDescriptionProvider>();
        if (provider == null)
        {
            return Task.CompletedTask;
        }

        var description = provider.GetDescription();

        writer.WriteStartObject("Storage");
        writer.WriteStartArray("Instances");
        foreach (var instance in description.Instances)
        {
            writer.WriteStartObject();
            writer.WriteString("Id", instance.Id.Value);
            writer.WriteString("Engine", instance.Engine);
            writer.WriteString("EngineVersion", instance.EngineVersion);
            writer.WriteStartArray("DataCategories");
            foreach (var dataCategory in instance.DataCategories)
            {
                writer.WriteStringValue(dataCategory.Value);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();

        return Task.CompletedTask;
    }
}
