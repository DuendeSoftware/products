// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Admin;
using Duende.IdentityServer.Admin.ApiResources;
using Duende.IdentityServer.Admin.ApiScopes;
using Duende.IdentityServer.Admin.Clients;
using Duende.IdentityServer.Admin.IdentityProviders;
using Duende.IdentityServer.Admin.IdentityResources;
using Duende.IdentityServer.Admin.SamlServiceProviders;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores.Storage;
using Duende.IdentityServer.Validation;
using Microsoft.Extensions.DependencyInjection;

namespace Duende.IdentityServer.IntegrationTests.Admin;

/// <summary>
/// A string lookup value for a Date or DateTime attribute, passed to <c>GetByAttributeAsync</c>, is parsed
/// as input the same way everywhere (Decision 20): a DateTime string without an offset is read as UTC,
/// never the server's local offset, and a Date string accepts <c>yyyy-MM-dd</c>. One test per admin:
/// <see cref="IClientAdmin"/>, <see cref="IApiScopeAdmin"/>, <see cref="IApiResourceAdmin"/>,
/// <see cref="IIdentityResourceAdmin"/>, <see cref="IIdentityProviderAdmin"/> and
/// <see cref="ISamlServiceProviderAdmin"/>. (Spaces and user profile lookups are covered in their own
/// test projects.)
/// </summary>
public sealed class DateTimeAttributeLookupTests
{
    private static readonly AttributeCode Stamp = AttributeCode.Create("stamp");
    private static readonly AttributeCode Birthday = AttributeCode.Create("birthday");
    private static readonly DateTimeOffset StoredInstant = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly StoredDate = new(2026, 1, 1);

    public sealed class Client_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.Client,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private IClientAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IClientAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var client = new CreateClient { ClientId = "lookup-client" };
            client.ExtendedProperties.Set(Stamp, StoredInstant);
            client.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(client, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00", _ct)).Item!.ClientId.ShouldBe("lookup-client", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.ClientId.ShouldBe("lookup-client");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.ClientId.ShouldBe("lookup-client");
            (await Admin.GetByAttributeAsync(Stamp, StoredInstant, _ct)).Item!.ClientId.ShouldBe("lookup-client");
            (await Admin.GetByAttributeAsync(Birthday, "2026-01-01", _ct)).Item!.ClientId.ShouldBe("lookup-client");
            (await Admin.GetByAttributeAsync(Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder
                    .AddClientConfigurationValidator<NopClientConfigurationValidator>()
                    .AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }

    public sealed class ApiScope_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.ApiScope,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private IApiScopeAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IApiScopeAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var scope = new CreateApiScope { Name = "lookup-scope" };
            scope.ExtendedProperties.Set(Stamp, StoredInstant);
            scope.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(scope, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00", _ct)).Item!.Name.ShouldBe("lookup-scope", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.Name.ShouldBe("lookup-scope");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.Name.ShouldBe("lookup-scope");
            (await Admin.GetByAttributeAsync(Stamp, StoredInstant, _ct)).Item!.Name.ShouldBe("lookup-scope");
            (await Admin.GetByAttributeAsync(Birthday, "2026-01-01", _ct)).Item!.Name.ShouldBe("lookup-scope");
            (await Admin.GetByAttributeAsync(Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder.AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }

    public sealed class ApiResource_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.ApiResource,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private IApiResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IApiResourceAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var resource = new CreateApiResource { Name = "lookup-resource" };
            resource.ExtendedProperties.Set(Stamp, StoredInstant);
            resource.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(resource, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00", _ct)).Item!.Name.ShouldBe("lookup-resource", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.Name.ShouldBe("lookup-resource");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.Name.ShouldBe("lookup-resource");
            (await Admin.GetByAttributeAsync(Stamp, StoredInstant, _ct)).Item!.Name.ShouldBe("lookup-resource");
            (await Admin.GetByAttributeAsync(Birthday, "2026-01-01", _ct)).Item!.Name.ShouldBe("lookup-resource");
            (await Admin.GetByAttributeAsync(Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder.AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }

    public sealed class IdentityResource_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.IdentityResource,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private IIdentityResourceAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityResourceAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var resource = new CreateIdentityResource { Name = "lookup-identity-resource" };
            resource.ExtendedProperties.Set(Stamp, StoredInstant);
            resource.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(resource, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00", _ct)).Item!.Name.ShouldBe("lookup-identity-resource", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.Name.ShouldBe("lookup-identity-resource");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.Name.ShouldBe("lookup-identity-resource");
            (await Admin.GetByAttributeAsync(Stamp, StoredInstant, _ct)).Item!.Name.ShouldBe("lookup-identity-resource");
            (await Admin.GetByAttributeAsync(Birthday, "2026-01-01", _ct)).Item!.Name.ShouldBe("lookup-identity-resource");
            (await Admin.GetByAttributeAsync(Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder.AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }

    public sealed class IdentityProvider_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.OidcIdentityProvider,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private IIdentityProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<IIdentityProviderAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var provider = new CreateIdentityProvider { Scheme = "lookup-idp", Type = "oidc" };
            provider.ExtendedProperties.Set(Stamp, StoredInstant);
            provider.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(provider, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Stamp, "2026-01-01T10:00:00", _ct)).Item!.Scheme.ShouldBe("lookup-idp", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.Scheme.ShouldBe("lookup-idp");
            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.Scheme.ShouldBe("lookup-idp");
            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Stamp, StoredInstant, _ct)).Item!.Scheme.ShouldBe("lookup-idp");
            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Birthday, "2026-01-01", _ct)).Item!.Scheme.ShouldBe("lookup-idp");
            (await Admin.GetByAttributeAsync(SchemaId.OidcIdentityProvider, Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder
                    .AddIdentityProviderConfigurationValidator<NopIdentityProviderConfigurationValidator>()
                    .AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }

    public sealed class SamlServiceProvider_lookups : IAsyncLifetime
    {
        private static readonly SchemaConfiguration Schema = new()
        {
            SchemaId = SchemaId.SamlServiceProvider,
            AttributeDefinitions =
            [
                new AttributeDefinition { Code = Stamp, AttributeType = new ScalarAttributeType(ScalarDataType.DateTime), IsUnique = true },
                new AttributeDefinition { Code = Birthday, AttributeType = new ScalarAttributeType(ScalarDataType.Date), IsUnique = true },
            ],
        };

        private readonly Ct _ct = TestContext.Current.CancellationToken;
        private ServiceProvider? _provider;
        private IServiceScope? _scope;
        private ISamlServiceProviderAdmin Admin => _scope!.ServiceProvider.GetRequiredService<ISamlServiceProviderAdmin>();

        [Fact]
        public async Task GetByAttributeAsync_parses_a_string_lookup_value_as_input()
        {
            var sp = new CreateSamlServiceProvider
            {
                EntityId = "https://lookup-sp.example.com",
                AssertionConsumerServiceUrls =
                [
                    new SamlIndexedEndpointConfiguration
                    {
                        Location = "https://lookup-sp.example.com/acs",
                        Binding = SamlBinding.HttpPost,
                        Index = 0,
                        IsDefault = true
                    }
                ]
            };
            sp.ExtendedProperties.Set(Stamp, StoredInstant);
            sp.ExtendedProperties.Set(Birthday, StoredDate);
            (await Admin.CreateAsync(sp, _ct)).IsSuccess.ShouldBeTrue();

            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00", _ct)).Item!.EntityId.ShouldBe("https://lookup-sp.example.com", "no offset is read as UTC");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T10:00:00Z", _ct)).Item!.EntityId.ShouldBe("https://lookup-sp.example.com");
            (await Admin.GetByAttributeAsync(Stamp, "2026-01-01T12:00:00+02:00", _ct)).Item!.EntityId.ShouldBe("https://lookup-sp.example.com");
            (await Admin.GetByAttributeAsync(Stamp, StoredInstant, _ct)).Item!.EntityId.ShouldBe("https://lookup-sp.example.com");
            (await Admin.GetByAttributeAsync(Birthday, "2026-01-01", _ct)).Item!.EntityId.ShouldBe("https://lookup-sp.example.com");
            (await Admin.GetByAttributeAsync(Stamp, "01/01/2026 10:00:00", _ct)).Found.ShouldBeFalse("a non-ISO string does not parse");
        }

        public async ValueTask InitializeAsync()
        {
            _provider = await StorageTestFixture.CreateProviderAsync(
                builder => builder
                    .AddSamlServiceProviderConfigurationValidator<NopSamlServiceProviderConfigurationValidator>()
                    .AddInMemoryDataExtensionSchemas([Schema]),
                _ct);
            _scope = _provider.CreateScope();
        }

        public async ValueTask DisposeAsync()
        {
            _scope?.Dispose();
            if (_provider is not null)
            {
                await _provider.DisposeAsync();
            }
        }
    }
}
