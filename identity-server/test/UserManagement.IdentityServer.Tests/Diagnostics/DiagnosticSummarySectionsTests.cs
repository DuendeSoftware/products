// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text.Json;
using Duende.IdentityServer;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Duende.IdentityServer.Services;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Otp;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Profiles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace IdentityServer8.UnitTests.Diagnostics;

/// <summary>
/// End-to-end tests for the diagnostic summary on a real DI container built like a host:
/// <c>AddIdentityServer</c> with <c>AddUserManagement</c>, <c>AddSpaces</c> and Sqlite storage,
/// resolving <see cref="DiagnosticDataService"/> and parsing <see cref="DiagnosticDataService.GetJsonStringAsync"/>.
/// </summary>
public sealed class DiagnosticSummarySectionsTests
{
    private static Ct Ct => TestContext.Current.CancellationToken;

    private sealed class CustomOtpDispatcher : IOtpDispatcher
    {
        public bool CanDispatch(OtpAddress address) => true;

        public Task DispatchAsync(OtpAddress address, PlainTextOtp otp, TimeSpan expiresAfter, Ct ct) =>
            Task.CompletedTask;
    }

    private sealed class ThrowingDiagnosticEntry : IDiagnosticEntry
    {
        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer) =>
            throw new InvalidOperationException("zzz-forbidden-exception-message");
    }

    private static WebApplication BuildFullHost(
        Action<IUserManagementBuilder>? configureUserManagement = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddFakeLogging();

        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(configureUserManagement ?? (_ => { }))
            .AddSpaces(_ => { });

        configureServices?.Invoke(builder.Services);

        return builder.Build();
    }

    private static WebApplication BuildPlainIdentityServerHost()
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddFakeLogging();

        _ = builder.Services.AddIdentityServer();

        return builder.Build();
    }

    private static async Task<JsonDocument> GetSummaryAsync(WebApplication app)
    {
        var service = app.Services.GetRequiredService<DiagnosticDataService>();
        var json = await service.GetJsonStringAsync(Ct.None);
        return JsonDocument.Parse(json);
    }

    [Fact]
    public async Task Summary_has_a_section_for_each_used_product()
    {
        await using var app = BuildFullHost();

        var result = await GetSummaryAsync(app);

        var userManagement = result.RootElement.GetProperty("UserManagement");
        userManagement.GetProperty("FeaturesUsed").ValueKind.ShouldBe(JsonValueKind.Array);
        userManagement.GetProperty("UserCount").ValueKind.ShouldBe(JsonValueKind.Object);
        userManagement.GetProperty("Configuration").ValueKind.ShouldBe(JsonValueKind.Object);
        userManagement.GetProperty("CustomImplementations").ValueKind.ShouldBe(JsonValueKind.Array);

        var spaces = result.RootElement.GetProperty("Spaces");
        spaces.GetProperty("Used").ValueKind.ShouldBe(JsonValueKind.False);
        spaces.GetProperty("ActiveSpaceCount").ValueKind.ShouldBe(JsonValueKind.Object);
        spaces.GetProperty("Options").ValueKind.ShouldBe(JsonValueKind.Object);

        var storage = result.RootElement.GetProperty("Storage");
        storage.GetProperty("Instances").ValueKind.ShouldBe(JsonValueKind.Array);
        storage.GetProperty("Instances").GetArrayLength().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Summary_omits_product_sections_when_products_not_used()
    {
        await using var app = BuildPlainIdentityServerHost();

        var result = await GetSummaryAsync(app);

        result.RootElement.TryGetProperty("UserManagement", out _).ShouldBeFalse();
        result.RootElement.TryGetProperty("Spaces", out _).ShouldBeFalse();
        result.RootElement.TryGetProperty("Storage", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Summary_omits_spaces_section_when_spaces_not_used()
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddFakeLogging();

        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(_ => { });

        await using var app = builder.Build();

        var result = await GetSummaryAsync(app);

        result.RootElement.TryGetProperty("UserManagement", out _).ShouldBeTrue();
        result.RootElement.TryGetProperty("Spaces", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Feature_appears_in_summary_only_after_use()
    {
        await using var app = BuildFullHost();

        var before = await GetSummaryAsync(app);
        before.RootElement.GetProperty("UserManagement").GetProperty("FeaturesUsed")
            .EnumerateArray().ShouldNotContain(f => f.GetProperty("Sku").GetString() == "UM-002");

        var validator = app.Services.GetRequiredService<UserManagementLicenseValidator>();
        validator.ValidateProfiles();

        var after = await GetSummaryAsync(app);
        after.RootElement.GetProperty("UserManagement").GetProperty("FeaturesUsed")
            .EnumerateArray().ShouldContain(f => f.GetProperty("Sku").GetString() == "UM-002");
    }

    [Fact]
    public async Task Replaced_service_appears_under_custom_implementations()
    {
        await using var defaultApp = BuildFullHost();
        var defaultResult = await GetSummaryAsync(defaultApp);
        defaultResult.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations")
            .EnumerateArray().ShouldNotContain(e => e.GetProperty("Service").GetString() == "IOtpDispatcher");

        await using var customApp = BuildFullHost(
            configureUserManagement: users => users.Authentication(auth => auth.UseOtpDispatcher<CustomOtpDispatcher>()));
        var customResult = await GetSummaryAsync(customApp);

        customResult.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations")
            .EnumerateArray().ShouldContain(e =>
                e.GetProperty("Service").GetString() == "IOtpDispatcher" &&
                e.GetProperty("Implementation").GetProperty("TypeName").GetString() == typeof(CustomOtpDispatcher).FullName);
    }

    [Fact]
    public async Task Summary_contains_no_forbidden_settings()
    {
        const string smtpHost = "zzz-forbidden-smtp-host.example.net";
        const string smtpSender = "zzz-forbidden-sender@example.net";
        const string smtpName = "ZzzForbiddenSenderName";
        const string smtpTemplate = "ZzzForbiddenPlainTextTemplate {Code}";
        const string scimAuthority = "https://zzz-forbidden-authority.example.net";
        const string scimAudience = "zzz-forbidden-audience";
        const string distinctiveUsername = "zzz-forbidden-username";
        const string distinctiveEmail = "zzz-forbidden-user@example.net";

        await using var app = BuildFullHost(
            users =>
            {
                users.Authentication(auth => auth.UseSmtpOtpDispatcher(options =>
                {
                    options.Host = smtpHost;
                    options.FromEmail = smtpSender;
                    options.FromName = smtpName;
                    options.PlainTextTemplate = smtpTemplate;
                }));
                users.EnableScim(_ => { });
                users.ConfigureScimOAuth(options =>
                {
                    options.Authority = scimAuthority;
                    options.Audience = scimAudience;
                });
            },
            configureServices: services =>
            {
                TestUserManagementLicense.Create().Register(services, TimeProvider.System);
                services.AddDynamicSchemaStorage();
            });

        await app.Services.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(Ct);
        await using var scope = app.Services.CreateAsyncScope();
        var schemaAdmin = scope.ServiceProvider.GetRequiredService<ISchemaAdmin>();
        var getResult = await schemaAdmin.GetAsync(SchemaId.UserProfile, Ct);
        var schemaConfig = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schemaConfig.AttributeDefinitions.Add(new AttributeDefinition
        {
            Code = AttributeCode.Create("username"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("username")
        });
        schemaConfig.AttributeDefinitions.Add(new AttributeDefinition
        {
            Code = AttributeCode.Create("email"),
            AttributeType = new ScalarAttributeType(ScalarDataType.String),
            Description = AttributeDescription.Create("email")
        });
        _ = getResult.Found
            ? await schemaAdmin.UpdateAsync(SchemaId.UserProfile, schemaConfig, getResult.Version!.Value, Ct)
            : await schemaAdmin.CreateAsync(schemaConfig, Ct);

        var profileAdmin = scope.ServiceProvider.GetRequiredService<IUserProfileAdmin>();
        var schema = await profileAdmin.GetSchemaAsync(Ct);
        var attributes = new AttributeValueCollection(schema);
        attributes.Set(AttributeCode.Create("username"), distinctiveUsername);
        attributes.Set(AttributeCode.Create("email"), distinctiveEmail);
        var createResult = await profileAdmin.CreateAsync(UserSubjectId.New(), attributes, Ct);
        createResult.IsSuccess.ShouldBeTrue($"Create failed: {createResult}");

        var json = await app.Services.GetRequiredService<DiagnosticDataService>().GetJsonStringAsync(Ct.None);

        json.ShouldNotContain(smtpHost);
        json.ShouldNotContain(smtpSender);
        json.ShouldNotContain(smtpName);
        json.ShouldNotContain(smtpTemplate);
        json.ShouldNotContain(scimAuthority);
        json.ShouldNotContain(scimAudience);
        json.ShouldNotContain(distinctiveUsername);
        json.ShouldNotContain(distinctiveEmail);
    }

    [Fact]
    public async Task Summary_includes_storage_names_and_scim_routes_as_configured()
    {
        const string customRoute = "/zzz-custom-scim-users-route";

        await using var app = BuildFullHost(
            users => users.EnableScim(_ => { }, endpoints => endpoints.Route = customRoute));

        var result = await GetSummaryAsync(app);

        var scim = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration").GetProperty("Scim");
        scim.GetProperty("Route").GetString().ShouldBe(customRoute);

        var storage = result.RootElement.GetProperty("Storage");
        var instances = storage.GetProperty("Instances").EnumerateArray().ToList();
        instances.ShouldNotBeEmpty();
        instances.ShouldContain(i => !string.IsNullOrEmpty(i.GetProperty("Id").GetString()));
        instances.ShouldContain(i => i.GetProperty("DataCategories").EnumerateArray().Any());
    }

    [Fact]
    public async Task Failing_section_is_logged_and_rest_of_summary_is_written()
    {
        await using var app = BuildFullHost(configureServices: services =>
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IDiagnosticEntry, ThrowingDiagnosticEntry>()));

        var json = await app.Services.GetRequiredService<DiagnosticDataService>().GetJsonStringAsync(Ct.None);
        var result = JsonDocument.Parse(json);

        result.RootElement.TryGetProperty("UserManagement", out _).ShouldBeTrue();
        result.RootElement.TryGetProperty("Spaces", out _).ShouldBeTrue();
        result.RootElement.TryGetProperty("Storage", out _).ShouldBeTrue();

        result.RootElement.GetProperty("FailedDiagnosticEntries").EnumerateArray()
            .Select(e => e.GetString())
            .ShouldContain(nameof(ThrowingDiagnosticEntry));

        json.ShouldNotContain("zzz-forbidden-exception-message");

        var logs = app.Services.GetRequiredService<FakeLogCollector>().GetSnapshot();
        logs.ShouldContain(r => r.Level == LogLevel.Error && r.Exception is InvalidOperationException &&
            r.Exception.Message == "zzz-forbidden-exception-message");
    }
}
