// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Buffers;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer;
using Duende.IdentityServer.Licensing.V2;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Duende.IdentityServer.Licensing.V2.Diagnostics.DiagnosticEntries;
using Duende.Storage.Sqlite;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.Otp;
using Duende.UserManagement.Authentication.Otp.Internal;
using Duende.UserManagement.Authentication.Passkeys;
using Duende.UserManagement.Authentication.Passwords;
using Duende.UserManagement.Scim.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdentityServer8.UnitTests.Diagnostics;

/// <summary>
/// Tests for <see cref="UserManagementDiagnosticEntry"/>, the <c>UserManagement</c> section of the diagnostic
/// summary. Builds real <c>AddIdentityServer().AddUserManagement(...)</c> containers so the registration wiring
/// (feature/default detection, SCIM presence) is exercised the same way a host would.
/// </summary>
public sealed class UserManagementDiagnosticEntryTests
{
    private static Ct Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Builds an IdentityServer + UserManagement host without starting it (so <c>ValidateOnStart</c> options
    /// validators do not run), and returns the registered <see cref="UserManagementDiagnosticEntry"/> together
    /// with the app for further setup (e.g. recording feature use or a user count through the tracker).
    /// </summary>
    private static async Task<(WebApplication App, UserManagementDiagnosticEntry Entry)> BuildAsync(
        Action<IUserManagementBuilder> configureUserManagement)
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();

        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(configureUserManagement);

        var app = builder.Build();

        var entry = app.Services.GetServices<IDiagnosticEntry>()
            .OfType<UserManagementDiagnosticEntry>()
            .Single();

        await Task.CompletedTask;
        return (app, entry);
    }

    private static async Task<JsonDocument> WriteAsync(UserManagementDiagnosticEntry entry)
    {
        var bufferWriter = new ArrayBufferWriter<byte>();
        await using var writer = new Utf8JsonWriter(bufferWriter, new JsonWriterOptions { Indented = false });
        writer.WriteStartObject();
        await entry.WriteAsync(new DiagnosticContext(DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow), writer);
        writer.WriteEndObject();
        await writer.FlushAsync();

        return JsonDocument.Parse(Encoding.UTF8.GetString(bufferWriter.WrittenSpan));
    }

    [Fact]
    public async Task Features_used_is_empty_before_any_feature_is_used()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        result.RootElement.GetProperty("UserManagement").GetProperty("FeaturesUsed").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Feature_appears_after_it_is_used()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        app.Services.GetRequiredService<LicenseUsageTracker>().FeatureUsed("UM-002");

        var result = await WriteAsync(entry);

        var featuresUsed = result.RootElement.GetProperty("UserManagement").GetProperty("FeaturesUsed");
        featuresUsed.EnumerateArray().ShouldContain(f => f.GetProperty("Sku").GetString() == "UM-002");
    }

    [Fact]
    public async Task User_count_is_null_before_first_count()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var userCount = result.RootElement.GetProperty("UserManagement").GetProperty("UserCount");
        userCount.GetProperty("Count").ValueKind.ShouldBe(JsonValueKind.Null);
        userCount.GetProperty("CountedAt").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task User_count_is_written_after_count()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        app.Services.GetRequiredService<LicenseUsageTracker>().RecordUserCount(42);

        var result = await WriteAsync(entry);

        var userCount = result.RootElement.GetProperty("UserManagement").GetProperty("UserCount");
        userCount.GetProperty("Count").GetInt64().ShouldBe(42);
        userCount.GetProperty("CountedAt").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [Fact]
    public async Task Default_otp_dispatcher_is_reported_as_logging_codes_only()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var dispatcher = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("OtpDispatcher");
        dispatcher.GetProperty("LogsCodesOnly").GetBoolean().ShouldBeTrue();
        var dispatchers = dispatcher.GetProperty("Dispatchers").EnumerateArray().ToList();
        dispatchers.Count.ShouldBe(1);
        dispatchers[0].GetProperty("Type").GetProperty("TypeName").GetString()
            .ShouldBe(typeof(LogOtpDispatcher).FullName);
        dispatchers[0].GetProperty("BuiltIn").GetBoolean().ShouldBeTrue();
    }

    private sealed class CustomOtpDispatcher : IOtpDispatcher
    {
        public bool CanDispatch(OtpAddress address) => true;

        public Task DispatchAsync(OtpAddress address, PlainTextOtp otp, TimeSpan expiresAfter, Ct ct) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task Custom_otp_dispatcher_is_reported_under_custom_implementations()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth => auth.UseOtpDispatcher<CustomOtpDispatcher>()));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var dispatcher = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("OtpDispatcher");
        dispatcher.GetProperty("LogsCodesOnly").GetBoolean().ShouldBeFalse();
        var dispatchers = dispatcher.GetProperty("Dispatchers").EnumerateArray().ToList();
        dispatchers.ShouldContain(d =>
            d.GetProperty("Type").GetProperty("TypeName").GetString() == typeof(CustomOtpDispatcher).FullName &&
            d.GetProperty("BuiltIn").GetBoolean() == false);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        customImplementations.EnumerateArray().ShouldContain(e =>
            e.GetProperty("Service").GetString() == "IOtpDispatcher" &&
            e.GetProperty("Implementation").GetProperty("TypeName").GetString() == typeof(CustomOtpDispatcher).FullName);
    }

    [Fact]
    public async Task Custom_sms_dispatcher_and_smtp_dispatcher_are_both_reported()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth =>
        {
            auth.UseSmtpOtpDispatcher(options =>
            {
                options.Host = "smtp.example.net";
                options.FromEmail = "noreply@example.net";
            });
            auth.UseOtpDispatcher<CustomOtpDispatcher>();
        }));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var dispatcher = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("OtpDispatcher");
        dispatcher.GetProperty("LogsCodesOnly").GetBoolean().ShouldBeFalse();

        var dispatchers = dispatcher.GetProperty("Dispatchers").EnumerateArray().ToList();
        dispatchers.ShouldContain(d =>
            d.GetProperty("Type").GetProperty("TypeName").GetString() == "Duende.UserManagement.Authentication.Otp.Internal.SmtpOtpDispatcher" &&
            d.GetProperty("BuiltIn").GetBoolean());
        dispatchers.ShouldContain(d =>
            d.GetProperty("Type").GetProperty("TypeName").GetString() == typeof(CustomOtpDispatcher).FullName &&
            d.GetProperty("BuiltIn").GetBoolean() == false);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        var otpEntries = customImplementations.EnumerateArray()
            .Where(e => e.GetProperty("Service").GetString() == "IOtpDispatcher")
            .ToList();
        otpEntries.Count.ShouldBe(1);
        otpEntries[0].GetProperty("Implementation").GetProperty("TypeName").GetString()
            .ShouldBe(typeof(CustomOtpDispatcher).FullName);
    }

    [Fact]
    public async Task Default_services_are_not_reported_as_custom_implementations()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        customImplementations.GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task Default_host_reports_no_custom_passkey_ceremonies_or_email_content_factory()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth => auth.UseSmtpOtpDispatcher(options =>
        {
            options.Host = "smtp.example.net";
            options.FromEmail = "noreply@example.net";
        })));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        customImplementations.EnumerateArray().ShouldNotContain(e => e.GetProperty("Service").GetString() == "IPasskeyCeremonies");
        customImplementations.EnumerateArray().ShouldNotContain(e => e.GetProperty("Service").GetString() == "IEmailContentFactory");
    }

    private sealed class CustomPasskeyCeremonies : IPasskeyCeremonies
    {
        public Task<PasskeyRegistrationSession> BeginRegistrationAsync(UserSubjectId userSubjectId, string userName, string userDisplayName, Ct ct) =>
            throw new NotSupportedException();

        public Task<PasskeyRegistrationCompleteResult> CompleteRegistrationAsync(PasskeyCompleteRegistrationRequest request, Ct ct) =>
            throw new NotSupportedException();

        public Task<PasskeyAuthenticationBeginResult> BeginAuthenticationAsync(Ct ct) =>
            throw new NotSupportedException();

        public Task<PasskeyAuthenticationBeginResult> BeginAuthenticationAsync(UserSubjectId userSubjectId, Ct ct) =>
            throw new NotSupportedException();

        public Task<PasskeyAuthenticationCompleteResult> CompleteAuthenticationAsync(PasskeyCompleteAuthenticationRequest request, Ct ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Replaced_passkey_ceremonies_is_reported_under_custom_implementations()
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(_ => { });
        // Registered after AddUserManagement, which is required: AddUserManagement's module registers the
        // built-in IPasskeyCeremonies after running the configure callback, so a replacement added inside the
        // callback would not be the last (effective) registration.
        builder.Services.AddTransient<IPasskeyCeremonies, CustomPasskeyCeremonies>();

        await using var app = builder.Build();
        var entry = app.Services.GetServices<IDiagnosticEntry>().OfType<UserManagementDiagnosticEntry>().Single();

        var result = await WriteAsync(entry);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        customImplementations.EnumerateArray().ShouldContain(e =>
            e.GetProperty("Service").GetString() == "IPasskeyCeremonies" &&
            e.GetProperty("Implementation").GetProperty("TypeName").GetString() == typeof(CustomPasskeyCeremonies).FullName);
    }

    private sealed class CustomEmailContentFactory : IEmailContentFactory
    {
        public Task<EmailContent> CreateAsync(PlainTextOtp otp, TimeSpan expiresAfter, Ct ct) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Replaced_email_content_factory_is_reported_under_custom_implementations()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth =>
        {
            auth.UseSmtpOtpDispatcher(options =>
            {
                options.Host = "smtp.example.net";
                options.FromEmail = "noreply@example.net";
            });
            auth.Services.AddSingleton<IEmailContentFactory, CustomEmailContentFactory>();
        }));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var customImplementations = result.RootElement.GetProperty("UserManagement").GetProperty("CustomImplementations");
        customImplementations.EnumerateArray().ShouldContain(e =>
            e.GetProperty("Service").GetString() == "IEmailContentFactory" &&
            e.GetProperty("Implementation").GetProperty("TypeName").GetString() == typeof(CustomEmailContentFactory).FullName);
    }

    [Fact]
    public async Task Scim_section_reports_limits_and_routes_when_enabled()
    {
        var (app, entry) = await BuildAsync(users => users.EnableScim(
            options =>
            {
                options.MaxResults = 50;
                options.MaxGroupMembersInResponse = 25;
                options.MaxBulkOperations = 10;
                options.MaxBulkPayloadSize = 123_000;
                options.ChangePassword = true;
            },
            endpoints => endpoints.Route = "/custom/Users"));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var scim = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration").GetProperty("Scim");
        scim.GetProperty("Enabled").GetBoolean().ShouldBeTrue();
        scim.GetProperty("MaxResults").GetInt32().ShouldBe(50);
        scim.GetProperty("MaxGroupMembersInResponse").GetInt32().ShouldBe(25);
        scim.GetProperty("MaxBulkOperations").GetInt32().ShouldBe(10);
        scim.GetProperty("MaxBulkPayloadSize").GetInt32().ShouldBe(123_000);
        scim.GetProperty("ChangePassword").GetBoolean().ShouldBeTrue();
        scim.GetProperty("Route").GetString().ShouldBe("/custom/Users");
        scim.GetProperty("GroupsRoute").GetString().ShouldBe("/scim/Groups");
        scim.GetProperty("MetadataRoute").GetString().ShouldBe("/scim");
        scim.GetProperty("BulkRoute").GetString().ShouldBe("/scim/Bulk");
    }

    [Fact]
    public async Task Scim_section_reports_disabled_when_not_enabled()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var scim = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration").GetProperty("Scim");
        scim.GetProperty("Enabled").GetBoolean().ShouldBeFalse();
        scim.TryGetProperty("MaxResults", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Scim_section_reports_effective_capability_for_a_default_scim_host()
    {
        // A default host (no explicit ChangePassword) auto-detects from the registered admin
        // services, which AddUserManagement registers by default, so the effective capability is
        // true even though the raw option value is null.
        var (app, entry) = await BuildAsync(users => users.EnableScim(_ => { }));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var scim = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration").GetProperty("Scim");
        scim.GetProperty("ChangePassword").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Built_in_signature_verifiers_are_reported_under_registered()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var verifiers = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("Registered").GetProperty("ISignatureVerifier");
        verifiers.EnumerateArray().ShouldContain(v => v.GetProperty("TypeName").GetString() == "Duende.UserManagement.Authentication.Passkeys.Internal.Es256SignatureVerifier");
        verifiers.GetArrayLength().ShouldBeGreaterThanOrEqualTo(10);
    }

    [Fact]
    public async Task Passkeys_allowed_origins_are_normalized_to_scheme_host_port()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth => auth.Configure(options => options.Passkeys.AllowedOrigins =
        [
            "https://user:password@example.com:1234/some/path?query=1#fragment",
            "not a uri"
        ])));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var origins = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("Authentication").GetProperty("Passkeys").GetProperty("AllowedOrigins");
        var values = origins.EnumerateArray().Select(o => o.GetString()).ToList();
        values.ShouldBe(["https://example.com:1234"]);
        values.ShouldNotContain(v => v!.Contains("user:password"));
        values.ShouldNotContain(v => v!.Contains("query"));
        values.ShouldNotContain(v => v!.Contains("fragment"));
    }

    [Fact]
    public async Task Passkey_relying_party_name_and_server_domain_are_reported_as_set_only()
    {
        const string relyingPartyName = "ZzzForbiddenRelyingPartyName";
        const string serverDomain = "zzz-forbidden-server-domain.example.net";

        var (app, entry) = await BuildAsync(users => users.Authentication(auth => auth.Configure(options =>
        {
            options.Passkeys.RelyingPartyName = relyingPartyName;
            options.Passkeys.ServerDomain = serverDomain;
        })));
        await using var app1 = app;

        var result = await WriteAsync(entry);
        var json = result.RootElement.GetProperty("UserManagement").GetRawText();

        json.ShouldNotContain(relyingPartyName);
        json.ShouldNotContain(serverDomain);

        var passkeys = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("Authentication").GetProperty("Passkeys");
        passkeys.GetProperty("RelyingPartyNameSet").GetBoolean().ShouldBeTrue();
        passkeys.GetProperty("ServerDomainSet").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Passkey_server_domain_is_reported_as_not_set_for_default_host()
    {
        var (app, entry) = await BuildAsync(_ => { });
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var passkeys = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("Authentication").GetProperty("Passkeys");
        passkeys.GetProperty("RelyingPartyNameSet").GetBoolean().ShouldBeTrue();
        passkeys.GetProperty("ServerDomainSet").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Section_contains_no_smtp_or_scim_oauth_settings()
    {
        const string smtpHost = "zzz-forbidden-smtp-host.example.net";
        const string smtpSender = "zzz-forbidden-sender@example.net";
        const string smtpName = "ZzzForbiddenSenderName";
        const string smtpTemplate = "ZzzForbiddenPlainTextTemplate {Code}";
        const string scimAuthority = "https://zzz-forbidden-authority.example.net";
        const string scimAudience = "zzz-forbidden-audience";

        var (app, entry) = await BuildAsync(users =>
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
        });
        await using var app1 = app;

        var result = await WriteAsync(entry);
        var json = result.RootElement.GetProperty("UserManagement").GetRawText();

        json.ShouldNotContain(smtpHost);
        json.ShouldNotContain(smtpSender);
        json.ShouldNotContain(smtpName);
        json.ShouldNotContain(smtpTemplate);
        json.ShouldNotContain(scimAuthority);
        json.ShouldNotContain(scimAudience);
    }

    [Fact]
    public async Task Scim_section_matches_resolver_for_a_non_default_scim_host()
    {
        // Non-default host: ChangePassword left unset with no password authenticator registered (so
        // auto-detection resolves to false), unlike the default host where it auto-detects to true.
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(users => users.EnableScim(_ => { }));
        builder.Services.RemoveAll<IPasswordAuthenticator>();

        await using var app = builder.Build();

        var entry = app.Services.GetServices<IDiagnosticEntry>().OfType<UserManagementDiagnosticEntry>().Single();
        var result = await WriteAsync(entry);
        var scim = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration").GetProperty("Scim");

        using var scope = app.Services.CreateScope();
        var resolver = scope.ServiceProvider.GetRequiredService<ScimCapabilityResolver>();

        scim.GetProperty("ChangePassword").GetBoolean().ShouldBe(resolver.ChangePasswordSupported);
        scim.GetProperty("ChangePassword").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Otp_dispatcher_section_reports_two_dispatchers_consistently()
    {
        var (app, entry) = await BuildAsync(users => users.Authentication(auth =>
        {
            auth.UseSmtpOtpDispatcher(options =>
            {
                options.Host = "smtp.example.net";
                options.FromEmail = "noreply@example.net";
                options.FromName = "Example";
            });
            auth.UseOtpDispatcher<CustomOtpDispatcher>();
        }));
        await using var app1 = app;

        var result = await WriteAsync(entry);

        var dispatcherSection = result.RootElement.GetProperty("UserManagement").GetProperty("Configuration")
            .GetProperty("OtpDispatcher");
        var dispatchers = dispatcherSection.GetProperty("Dispatchers").EnumerateArray().ToList();
        dispatchers.Count.ShouldBe(2);

        var actualDispatchers = app.Services.GetServices<IOtpDispatcher>().ToList();
        actualDispatchers.Count.ShouldBe(2);
        foreach (var actual in actualDispatchers)
        {
            var reported = dispatchers.Single(d => d.GetProperty("Type").GetProperty("TypeName").GetString() == actual.GetType().FullName);
            var expectedBuiltIn = actual.GetType() != typeof(CustomOtpDispatcher);
            reported.GetProperty("BuiltIn").GetBoolean().ShouldBe(expectedBuiltIn);
        }

        dispatcherSection.GetProperty("LogsCodesOnly").GetBoolean().ShouldBeFalse();
    }
}
