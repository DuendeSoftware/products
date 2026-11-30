// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityServer.UnitTests.Admin;

public class UnsupportedAdminRegistrationTests
{
    [Fact]
    public void Resolving_a_disabled_admin_service_names_the_registration_calls_that_enable_it()
    {
        var services = new ServiceCollection();
        services.DisableAdmin<IClientAdmin>("in-memory stores");
        using var provider = services.BuildServiceProvider();

        var ex = Should.Throw<NotSupportedException>(() => provider.GetRequiredService<IClientAdmin>());

        ex.Message.ShouldStartWith("IClientAdmin is not supported when using in-memory stores.");
        ex.Message.ShouldContain("AddConfigurationStorage()");
    }
}