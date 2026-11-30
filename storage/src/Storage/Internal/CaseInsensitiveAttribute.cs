// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Duende.Storage.Internal;

/// <summary>
/// Declares that a string property of an <see cref="IDataStorageKey"/> record is case-insensitive, so its
/// value is folded to uppercase (using <see cref="string.ToUpperInvariant"/>) before the key is serialized
/// and hashed.
/// </summary>
/// <remarks>
/// This type is for usage by Duende Software products, is not supported for end user consumption, and not subject to semantic versioning rules.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CaseInsensitiveAttribute : JsonConverterAttribute
{
    /// <inheritdoc />
    public override JsonConverter CreateConverter(Type typeToConvert)
    {
        if (typeToConvert != typeof(string))
        {
            throw new InvalidOperationException(
                $"[{nameof(CaseInsensitiveAttribute)}] can only be applied to string properties, but the property is of type '{typeToConvert}'.");
        }

        return new CaseInsensitiveConverter();
    }

    private sealed class CaseInsensitiveConverter : JsonConverter<string?>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString();

        public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStringValue(StringNormalization.Fold(value));
        }
    }
}
