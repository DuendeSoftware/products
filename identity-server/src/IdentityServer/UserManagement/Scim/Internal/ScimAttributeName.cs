// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

namespace Duende.UserManagement.Scim.Internal;

internal static class ScimAttributeName
{
    /// <summary>
    /// Removes the <paramref name="schemaUrn"/> prefix from an attribute name or path given in the
    /// RFC 7644 §3.10 notation, for example <c>urn:ietf:params:scim:schemas:core:2.0:User:userName</c>
    /// becomes <c>userName</c>. A name without that prefix, including one with another schema's URN,
    /// is returned unchanged.
    /// </summary>
    internal static string RemoveSchemaUrn(string name, string schemaUrn) =>
        name.Length > schemaUrn.Length + 1
        && name[schemaUrn.Length] == ':'
        && name.StartsWith(schemaUrn, StringComparison.OrdinalIgnoreCase)
            ? name[(schemaUrn.Length + 1)..]
            : name;
}
