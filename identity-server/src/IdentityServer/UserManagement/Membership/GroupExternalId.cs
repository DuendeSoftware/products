// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Membership;

/// <summary>Represents an identifier for a group that is assigned by an external system.</summary>
[StringValue]
public partial record GroupExternalId
{
    internal const int MaxLength = 200;

    /// <summary>Gets the normalized string value of the group's external identifier.</summary>
    public string Value { get; }

    static string Normalize(string value) => value.Trim();

    private static bool TryValidate(string input, out IReadOnlyList<string>? errors)
    {
        errors = null;

        if (input.Contains('\0', StringComparison.Ordinal))
        {
            errors = ["Must not contain a null character (U+0000)."];
            return false;
        }

        return true;
    }

    internal static GroupExternalId Load(string value) => new(value);
}
