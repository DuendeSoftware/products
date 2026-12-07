// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer.Licensing.V2;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace IdentityServer.UnitTests.Licensing.V2;

public class ServiceRegistrationInspectorTests
{
    private interface IThing;
    private class DefaultThing : IThing;
    private class CustomThing : IThing;

    [Fact]
    public void Default_registration_is_not_custom()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IThing, DefaultThing>();
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var effective = inspector.GetEffective(typeof(IThing), [typeof(DefaultThing)]);

        effective.ShouldNotBeNull();
        effective.IsCustom.ShouldBeFalse();
        effective.ImplementationType.ShouldBe(typeof(DefaultThing));
        effective.IsFactory.ShouldBeFalse();
    }

    [Fact]
    public void Later_registration_replaces_default_and_is_custom()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IThing, DefaultThing>();
        services.AddSingleton<IThing, CustomThing>();
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var effective = inspector.GetEffective(typeof(IThing), [typeof(DefaultThing)]);

        effective.ShouldNotBeNull();
        effective.IsCustom.ShouldBeTrue();
        effective.ImplementationType.ShouldBe(typeof(CustomThing));
        effective.IsFactory.ShouldBeFalse();
    }

    [Fact]
    public void Factory_registration_is_reported_as_custom()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IThing, DefaultThing>();
        services.AddSingleton<IThing>(_ => new CustomThing());
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var effective = inspector.GetEffective(typeof(IThing), [typeof(DefaultThing)]);

        effective.ShouldNotBeNull();
        effective.IsCustom.ShouldBeTrue();
        effective.IsFactory.ShouldBeTrue();
        effective.ImplementationType.ShouldBeNull();
    }

    [Fact]
    public void Keyed_registrations_are_ignored()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IThing, DefaultThing>();
        services.AddKeyedSingleton<IThing, CustomThing>("key");
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var effective = inspector.GetEffective(typeof(IThing), [typeof(DefaultThing)]);

        effective.ShouldNotBeNull();
        effective.IsCustom.ShouldBeFalse();
        effective.ImplementationType.ShouldBe(typeof(DefaultThing));

        var all = inspector.GetAll(typeof(IThing));
        all.Count.ShouldBe(1);
        all[0].ImplementationType.ShouldBe(typeof(DefaultThing));
    }

    [Fact]
    public void GetInstance_returns_the_registered_instance_without_resolving_services()
    {
        var services = new ServiceCollection();
        var instance = new DefaultThing();
        services.AddSingleton(instance);
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var resolved = inspector.GetInstance<DefaultThing>(typeof(DefaultThing));

        resolved.ShouldBeSameAs(instance);
    }

    [Fact]
    public void GetInstance_returns_null_when_there_is_no_instance_registration()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IThing, DefaultThing>();
        var inspector = new ServiceRegistrationInspector(new ServiceCollectionAccessor(services));

        var resolved = inspector.GetInstance<DefaultThing>(typeof(IThing));

        resolved.ShouldBeNull();
    }
}
