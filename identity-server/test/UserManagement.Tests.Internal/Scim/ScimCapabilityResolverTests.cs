// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.UserManagement.Scim.Internal;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimCapabilityResolverTests
{
    [Fact]
    public void Explicit_capability_does_not_resolve_the_related_service()
    {
        var result = ScimCapabilityResolver.Resolve(true, () => throw new InvalidOperationException("Should not be called"));

        result.ShouldBeTrue();
    }
}
