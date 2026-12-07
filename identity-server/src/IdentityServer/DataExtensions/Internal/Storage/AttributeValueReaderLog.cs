// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
#nullable enable

using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.DataExtensions.Internal.Storage;

internal static partial class AttributeValueReaderLog
{
    [LoggerMessage(
        EventName = nameof(StoredAttributeValuesSkipped),
        Level = LogLevel.Warning,
        Message = "Data for entity {EntityType} with ID {EntityId} no longer matches schema {SchemaId}. The values {InvalidPaths} are no longer valid and are skipped when reading. Writing this entity back will permanently remove the invalid values.")]
    internal static partial void StoredAttributeValuesSkipped(this ILogger logger, string entityType, string entityId, string schemaId, string invalidPaths);
}
