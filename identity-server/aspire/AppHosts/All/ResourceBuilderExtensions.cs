// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

// TODO: remove pragma?
using Aspire.Hosting.Dotnet;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace AppHosts.All;
#pragma warning restore IDE0130

internal static class ResourceBuilderExtensions
{
    public static IResourceBuilder<DotnetProjectResource> AddIdentityAndApiReferences(this IResourceBuilder<DotnetProjectResource> builder,
        IDictionary<string, IResourceBuilder<DotnetProjectResource>> registry)
    {
        string[] referenceNames = ["is-host", "simple-api", "resource-based-api", "dpop-api", "mtls-api"];

        foreach (var referenceName in referenceNames)
        {
            if (registry.TryGetValue(referenceName, out var reference))
            {
                builder = builder
                    .WithReference(reference)
                    .WithEnvironment(
                        name: referenceName,
                        endpointReference: reference.GetEndpoint(name: "https")
                    );
            }
        }
        return builder;
    }
}
