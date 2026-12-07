// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.Licensing.V2.Diagnostics;

/// <summary>
/// Inspects the application's <see cref="IServiceCollection"/> (via <see cref="ServiceCollectionAccessor"/>) to
/// find the effective implementation of a service type, without resolving anything from the container. "Effective"
/// means the last non-keyed registration, matching how <c>GetService{T}</c> resolves.
/// </summary>
internal class ServiceRegistrationInspector(ServiceCollectionAccessor serviceCollectionAccessor)
{
    /// <summary>
    /// Returns the effective (last non-keyed) registration for <paramref name="serviceType"/>, or
    /// <see langword="null"/> when there is none. <paramref name="defaults"/> are the built-in implementation
    /// types; a registration is considered custom when its implementation type is not one of them, or when it is a
    /// factory registration (whose implementation type cannot be determined by descriptor inspection).
    /// </summary>
    public EffectiveRegistration? GetEffective(Type serviceType, IReadOnlyCollection<Type> defaults)
    {
        var descriptor = serviceCollectionAccessor.ServiceCollection
            .Where(d => d.ServiceType == serviceType && !d.IsKeyedService)
            .LastOrDefault();

        if (descriptor is null)
        {
            return null;
        }

        var implementationType = GetImplementationType(descriptor);
        var isFactory = implementationType is null;
        var isCustom = isFactory || !defaults.Contains(implementationType);

        return new EffectiveRegistration(isCustom, implementationType, isFactory);
    }

    /// <summary>
    /// Returns every non-keyed registration for <paramref name="serviceType"/>, in registration order.
    /// </summary>
    public IReadOnlyList<RegisteredService> GetAll(Type serviceType) =>
        serviceCollectionAccessor.ServiceCollection
            .Where(d => d.ServiceType == serviceType && !d.IsKeyedService)
            .Select(d =>
            {
                var implementationType = GetImplementationType(d);
                return new RegisteredService(implementationType, implementationType is null);
            })
            .ToList();

    /// <summary>
    /// Returns the registered instance of <typeparamref name="T"/> for <paramref name="serviceType"/>, read
    /// directly from the descriptor's <c>ImplementationInstance</c> (no container resolution), or
    /// <see langword="null"/> when there is no such instance registration.
    /// </summary>
    public T? GetInstance<T>(Type serviceType)
        where T : class =>
        serviceCollectionAccessor.ServiceCollection
            .Where(d => d.ServiceType == serviceType && !d.IsKeyedService)
            .Select(d => d.ImplementationInstance as T)
            .LastOrDefault(instance => instance is not null);

    private static Type? GetImplementationType(ServiceDescriptor descriptor) =>
        descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType();

    /// <summary>
    /// Writes <paramref name="type"/> as <c>{ TypeName, Assembly, AssemblyVersion }</c>, the same shape used by
    /// <see cref="DiagnosticEntries.RegisteredImplementationsDiagnosticEntry"/>. Writes the string <c>"Factory"</c>
    /// instead when <paramref name="type"/> is <see langword="null"/> (a factory registration).
    /// </summary>
    public static void WriteType(Utf8JsonWriter writer, Type? type)
    {
        if (type is null)
        {
            writer.WriteStringValue("Factory");
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("TypeName", type.FullName);
        writer.WriteString("Assembly", type.Assembly.GetName().Name);
        writer.WriteString("AssemblyVersion", type.Assembly.GetName().Version?.ToString());
        writer.WriteEndObject();
    }

    internal sealed record EffectiveRegistration(bool IsCustom, Type? ImplementationType, bool IsFactory);

    internal sealed record RegisteredService(Type? ImplementationType, bool IsFactory);
}
