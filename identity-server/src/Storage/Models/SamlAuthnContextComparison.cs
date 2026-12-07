// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

namespace Duende.IdentityServer.Models;

/// <summary>How the identity provider should compare authentication contexts to the requested class.</summary>
public enum SamlAuthnContextComparison
{
    /// <summary>Require the requested class. This is the default.</summary>
    Exact = 0,

    /// <summary>Require a context at least as strong as the requested class.</summary>
    Minimum = 1,

    /// <summary>Request a context at most as strong as the requested class.</summary>
    Maximum = 2,

    /// <summary>Require a context stronger than the requested class.</summary>
    Better = 3
}
