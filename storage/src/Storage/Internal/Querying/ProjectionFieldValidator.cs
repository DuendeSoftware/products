// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.Storage.Internal.Querying.Fields;

namespace Duende.Storage.Internal.Querying;

/// <summary>
/// Validates a set of fields requested for projection (<c>QueryFieldsAsync</c>), before any storage engine
/// executes the query.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
internal static class ProjectionFieldValidator
{
    /// <summary>
    /// Every storage engine's projection query (page and cursor pagination alike) selects values by
    /// <see cref="Field.PathId"/> but materializes the result into a dictionary keyed by the field's path
    /// text (<see cref="ProjectedResult.Fields"/>). A sensitive and an insensitive field sharing the same
    /// path text have different <see cref="Field.PathId"/> values but collide on that dictionary key, so
    /// one of the two values would silently overwrite the other. Call this once, before invoking any
    /// engine, to reject such a request up front.
    /// </summary>
    /// <param name="fields">The fields requested for projection.</param>
    /// <exception cref="ArgumentException">
    /// Two fields in <paramref name="fields"/> share the same path text but a different <see cref="StringCasing"/>.
    /// </exception>
    public static void ValidateNoCasingCollisions(IReadOnlyCollection<Field> fields)
    {
        Dictionary<string, StringCasing>? seen = null;

        foreach (var field in fields)
        {
            seen ??= new Dictionary<string, StringCasing>(fields.Count);

            if (seen.TryGetValue(field.Path, out var existingCasing))
            {
                if (existingCasing != field.Casing)
                {
                    throw new ArgumentException(
                        $"fields '{field.Path}' requested with different casing",
                        nameof(fields));
                }

                continue;
            }

            seen[field.Path] = field.Casing;
        }
    }
}
