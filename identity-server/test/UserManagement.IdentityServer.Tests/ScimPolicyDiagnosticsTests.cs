// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Duende.IdentityServer;
using Duende.Storage.Sqlite;
using Duende.UserManagement;
using Duende.UserManagement.Scim;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace IdentityServer8.UnitTests;

public sealed class ScimPolicyDiagnosticsTests
{
    private static Ct Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Shared_policy_is_reported_for_both_operations_during_startup_validation()
    {
        const string secretMarker = "not-for-logs";
        await using var app = BuildApp(
            users => users.EnableScim(_ => { }),
            services =>
            {
                // A host validator registered first suppresses the built-in validator's TryAdd.
                _ = services.AddOptions<ScimOAuthOptions>().Validate(_ => true);
                _ = services.Configure<ScimOAuthOptions>(options =>
                {
                    options.AuthorizationPolicyName = "SharedPolicy";
                    options.Authority = $"https://issuer.example.com/{secretMarker}";
                    options.Audience = secretMarker;
                });
            },
            mapScim: false);
        await app.StartAsync(Ct);

        var warnings = Warnings(app);
        AssertPolicies(warnings, ("read", "SharedPolicy"), ("write", "SharedPolicy"));
        warnings.ShouldAllBe(w => !w.Message.Contains(secretMarker, StringComparison.Ordinal));
        using (var scope = app.Services.CreateScope())
        {
            _ = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<ScimOAuthOptions>>().Value;
        }

        AssertPolicies(Warnings(app), ("read", "SharedPolicy"), ("write", "SharedPolicy"));
        foreach (var warning in warnings)
        {
            warning.Message.ShouldContain("scope requirements replace the defaults");
            warning.Message.ShouldContain("credential validation depends on the selected or default scheme");
            warning.StructuredState.ShouldNotBeNull()
                .ShouldNotContain(pair => pair.Value != null && pair.Value.Contains(secretMarker, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Host_options_validator_does_not_suppress_scim_startup_validation()
    {
        await using var app = BuildApp(
            users => users.EnableScim(_ => { }),
            services =>
            {
                _ = services.AddOptions<ScimOAuthOptions>().Validate(_ => true);
                _ = services.Configure<ScimOAuthOptions>(options => options.Audience = "");
            });

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(Ct));

        exception.Message.ShouldContain("ScimOAuthOptions.Audience must not be empty");
    }

    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    public async Task Specific_policy_is_reported_only_for_its_operation(string operation)
    {
        await using var app = BuildApp(users =>
        {
            _ = users.ConfigureScimOAuth(options =>
            {
                if (operation == "read")
                {
                    options.ReadAuthorizationPolicyName = "ReadPolicy";
                }
                else
                {
                    options.WriteAuthorizationPolicyName = "WritePolicy";
                }
            });
            _ = users.EnableScim(_ => { }, _ => { });
        });

        await app.StartAsync(Ct);

        AssertPolicies(Warnings(app), (operation, operation == "read" ? "ReadPolicy" : "WritePolicy"));
    }

    [Fact]
    public async Task Specific_policy_takes_precedence_and_shared_policy_remains_the_other_fallback()
    {
        await using var app = BuildApp(users =>
        {
            _ = users.EnableScim(_ => { });
            _ = users.ConfigureScimOAuth(options =>
            {
                options.AuthorizationPolicyName = "SharedPolicy";
                options.ReadAuthorizationPolicyName = "ReadPolicy";
                options.WriteAuthorizationPolicyName = " ";
            });
        });

        await app.StartAsync(Ct);

        AssertPolicies(Warnings(app), ("read", "ReadPolicy"), ("write", "SharedPolicy"));
    }

    [Fact]
    public async Task Shadowed_shared_policy_is_not_reported_and_repeated_enabling_does_not_duplicate_warnings()
    {
        await using var app = BuildApp(users =>
        {
            _ = users.EnableScim(_ => { });
            _ = users.EnableScim(_ => { }, _ => { });
            _ = users.ConfigureScimOAuth(options =>
            {
                options.AuthorizationPolicyName = "ShadowedPolicy";
                options.ReadAuthorizationPolicyName = "ReadPolicy";
                options.WriteAuthorizationPolicyName = "WritePolicy";
            });
        });

        await app.StartAsync(Ct);

        AssertPolicies(Warnings(app), ("read", "ReadPolicy"), ("write", "WritePolicy"));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(" ", " ", " ")]
    [InlineData("ShadowedPolicy", "duendescimread", "DUENDESCIMWRITE")]
    [InlineData(null, "duendescimwrite", "DUENDESCIMREAD")]
    public async Task Unset_or_builtin_policies_do_not_produce_warnings(string? shared, string? read, string? write)
    {
        await using var app = BuildApp(users =>
        {
            _ = users.EnableScim(_ => { });
            _ = users.ConfigureScimOAuth(options =>
            {
                options.AuthorizationPolicyName = shared;
                options.ReadAuthorizationPolicyName = read;
                options.WriteAuthorizationPolicyName = write;
            });
        });

        await app.StartAsync(Ct);

        Warnings(app).ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_scim_startup_does_not_resolve_scim_options()
    {
        await using var app = BuildApp(
            users => users.ConfigureScimOAuth(options => options.AuthorizationPolicyName = "UnusedPolicy"),
            services => services.AddOptions<ScimOAuthOptions>().Validate(_ => false, "Options must not be resolved."));

        await app.StartAsync(Ct);

        Warnings(app).ShouldBeEmpty();
    }

    private static WebApplication BuildApp(
        Action<IUserManagementBuilder> configure,
        Action<IServiceCollection>? configureServices = null,
        bool mapScim = false)
    {
        var builder = WebApplication.CreateBuilder();
        _ = builder.WebHost.UseTestServer();
        _ = builder.Services.AddFakeLogging();
        configureServices?.Invoke(builder.Services);
        if (mapScim)
        {
            _ = TestUserManagementLicense.Create().Register(builder.Services, TimeProvider.System);
        }

        _ = builder.Services.AddIdentityServer()
            .AddStorage(storage => storage.AddSqliteInMemory())
            .AddUserManagement(configure);

        var app = builder.Build();
        if (mapScim)
        {
            _ = app.MapScim();
        }

        return app;
    }

    private static FakeLogRecord[] Warnings(WebApplication app) =>
        app.Services.GetRequiredService<FakeLogCollector>().GetSnapshot()
            .Where(record => record.Id.Name == "ScimCustomAuthorizationPolicy")
            .ToArray();

    private static void AssertPolicies(FakeLogRecord[] warnings, params (string Operation, string PolicyName)[] expected)
    {
        warnings.ShouldAllBe(record => record.Level == LogLevel.Warning &&
            record.Category == "Duende.UserManagement.Scim.Internal.ScimPolicyWarningValidator");
        var actual = warnings.Select(record =>
        {
            var state = record.StructuredState.ShouldNotBeNull();
            return (state.Single(pair => pair.Key == "Operation").Value.ShouldNotBeNull(),
                state.Single(pair => pair.Key == "PolicyName").Value.ShouldNotBeNull());
        }).ToArray();
        actual.ShouldBe(expected);
    }
}
