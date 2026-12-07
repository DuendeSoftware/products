// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Internal.Saml.Sp;
using Duende.IdentityServer.Internal.Saml.Sp.Protocol;
using Duende.IdentityServer.Models;

namespace UnitTests.Saml.Sp;

public class RequestedAuthnContextMapperTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(SamlAuthnContextComparison.Exact)]
    [InlineData(SamlAuthnContextComparison.Minimum)]
    [InlineData(SamlAuthnContextComparison.Maximum)]
    [InlineData(SamlAuthnContextComparison.Better)]
    public void requested_authn_context_maps_each_comparison_explicitly(
        SamlAuthnContextComparison? comparison)
    {
        var result = RequestedAuthnContextMapper.Map("urn:example:staff", comparison, "test-saml");
        var expected = Enum.Parse<AuthnContextComparisonType>(
            comparison?.ToString() ?? nameof(AuthnContextComparisonType.Exact));

        result!.Comparison.ShouldBe(expected);
    }
}
