// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;

namespace Duende.IdentityServer.IntegrationTests.Admin;

/// <summary>
/// The shared set of non-compliant extended-property values every write path must reject
/// (plan Task 3, step 7): built with <see cref="AttributeValue.Load{T}"/>, the same way a caller
/// bypassing the mutable collection's own checks would build them. A string code is any schema-defined
/// top-level string attribute, a detail code a complex attribute with a single Integer property named
/// "age", and a details code a list of that same complex shape.
/// </summary>
internal static class ExtendedPropertyRejectionCases
{
    internal static IReadOnlyList<(string Name, AttributeValue Value)> Build(
        AttributeCode stringCode, AttributeCode detailCode, AttributeCode detailsCode) =>
    [
        ("unknown nested property", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["bogus"] = "x" })),

        ("wrongly typed nested value", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = "abc" })),

        ("wrongly typed list element", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = "abc" } })),

        ("nested null", AttributeValue.Load(detailCode,
            (IReadOnlyDictionary<string, object>)new Dictionary<string, object> { ["age"] = null! })),

        ("list-element null", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { null! })),

        ("null inside a list element's dictionary", AttributeValue.Load(detailsCode,
            (IReadOnlyList<object>)new List<object> { new Dictionary<string, object> { ["age"] = null! } })),

        ("top-level string holding null", AttributeValue.Load<string>(stringCode, null!)),
    ];
}
