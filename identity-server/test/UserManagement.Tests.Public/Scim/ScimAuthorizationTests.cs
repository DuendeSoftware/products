// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Duende.UserManagement;
using Duende.UserManagement.Scim;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimAuthorizationTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    internal static async Task ShouldBeScimError(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/scim+json");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = doc.RootElement;
        root.GetProperty("schemas").EnumerateArray().Select(x => x.GetString())
            .ShouldContain("urn:ietf:params:scim:api:messages:2.0:Error");
        root.GetProperty("status").GetString().ShouldBe(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        root.GetProperty("detail").GetString().ShouldBe(status == HttpStatusCode.Unauthorized
            ? "Authentication is required to access this resource."
            : "The request is not authorized to perform this operation.");
    }

    [Fact]
    public async Task ShouldReturn401WhenNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Single().Scheme.ShouldBe("Bearer");
    }

    [Fact]
    public async Task ShouldReturn401WhenInvalidSignature()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateTokenWithWrongSignature("scim"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Single().ToString().ShouldContain("error=\"invalid_token\"");
    }

    [Fact]
    public async Task ShouldReturn401WhenExpiredToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateExpiredToken("scim"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ShouldReturn401WhenWrongAudience()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateTokenWithWrongAudience("scim"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("non-token")]
    [InlineData("Bearer garbage")]
    public async Task ShouldReturnScimErrorOn401ForMalformedCredentials(string authorization)
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.First().Scheme.ShouldBe("Bearer");
    }

    [Fact]
    public async Task ShouldReturn403OnWriteEndpointWithOnlyReadScope()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "forbidden-user" };
        var response = await client.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Single().ToString().ShouldBe("Bearer error=\"insufficient_scope\"");
    }

    [Fact]
    public async Task ShouldReturn200OnReadEndpointWithReadScope()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldReturn200OnReadEndpointWithFullScope()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim"));

        var response = await client.GetAsync("/scim/Users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldHandleSpaceDelimitedScopeClaim()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateTokenWithSpaceDelimitedScopes("scim", "scim.read"));

        var response = await client.GetAsync("/scim/Users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldReturn200OnMetadataEndpointsWithNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var serviceProviderConfig = await client.GetAsync("/scim/ServiceProviderConfig");
        var resourceTypes = await client.GetAsync("/scim/ResourceTypes");
        var schemas = await client.GetAsync("/scim/Schemas");

        serviceProviderConfig.StatusCode.ShouldBe(HttpStatusCode.OK);
        resourceTypes.StatusCode.ShouldBe(HttpStatusCode.OK);
        schemas.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldReturn403OnGroupWriteEndpointWithOnlyReadScope()
    {
        await Fixture.InitializeAsync();
        var groupClient = Fixture.BuildScimGroupClient(null);
        groupClient.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var payload = new { schemas = new[] { ScimHttpClient.GroupSchemaUrn }, displayName = "forbidden-group" };
        var response = await groupClient.PostAsync("/scim/Groups", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ShouldReturn200OnGroupReadEndpointWithFullScope()
    {
        await Fixture.InitializeAsync();
        var groupClient = Fixture.BuildScimGroupClient(null);
        groupClient.SetBearerToken(ScimFixture.CreateAccessToken("scim"));

        var response = await groupClient.GetAsync("/scim/Groups");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Gap 1: Bulk endpoint authorization

    [Fact]
    public async Task ShouldReturn401OnBulkEndpointWithNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var payload = new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = Array.Empty<object>()
        };
        var response = await client.PostAsync(ScimHttpClient.BulkRoute, ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ShouldReturn403OnBulkEndpointWithOnlyReadScope()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var payload = new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = Array.Empty<object>()
        };
        var response = await client.PostAsync(ScimHttpClient.BulkRoute, ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
    }

    // Gap 3: Groups read with scim.read scope

    [Fact]
    public async Task ShouldReturn200OnGroupReadEndpointWithReadScope()
    {
        await Fixture.InitializeAsync();
        var groupClient = Fixture.BuildScimGroupClient(null);
        groupClient.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await groupClient.GetAsync("/scim/Groups");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Gap 5: .search endpoints auth

    [Fact]
    public async Task ShouldReturn401OnSearchEndpointWithNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var payload = new { schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn } };
        var response = await client.PostAsync("/scim/Users/.search", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ShouldReturn200OnSearchEndpointWithReadScope()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var payload = new { schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn } };
        var response = await client.PostAsync("/scim/Users/.search", ScimHttpClient.ScimJsonContent(payload));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Gap 6: Per-ID endpoint auth

    [Fact]
    public async Task ShouldReturn401OnGetUserByIdWithNoToken()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("auth-test-user-get");

        var unauthClient = Fixture.BuildScimClient(null);
        var response = await unauthClient.GetAsync($"/scim/Users/{userId}");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ShouldReturn403OnPutUserByIdWithOnlyReadScope()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("auth-test-user-put");

        var readOnlyClient = Fixture.BuildScimClient(null);
        readOnlyClient.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "updated-name" };
        var response = await readOnlyClient.PutAsync($"/scim/Users/{userId}", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ShouldReturn401OnDeleteUserByIdWithNoToken()
    {
        await Fixture.InitializeAsync();
        var userId = await Fixture.CreateUserAsync("auth-test-user-delete");

        var unauthClient = Fixture.BuildScimClient(null);
        var response = await unauthClient.DeleteAsync($"/scim/Users/{userId}");

        await ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    // Gap 7: Metadata by-ID anonymous access

    [Fact]
    public async Task ShouldReturn200OnResourceTypeByIdWithNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var response = await client.GetAsync("/scim/ResourceTypes/User");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldReturn200OnSchemaByIdWithNoToken()
    {
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var response = await client.GetAsync($"/scim/Schemas/{ScimHttpClient.UserSchemaUrn}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldReturnScimErrorsOn401And403WhenPolicyUsesHostAuthenticationScheme()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = HostSchemePolicyName;
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null);
            _ = services.AddAuthorizationBuilder()
                .AddPolicy(HostSchemePolicyName, policy => policy
                    .AddAuthenticationSchemes(HostSchemeName)
                    .RequireClaim("allowed"));
        };
        await Fixture.InitializeAsync();

        var anonymous = Fixture.BuildScimClient(null);
        var unauthorized = await anonymous.GetAsync("/scim/Users");
        await ShouldBeScimError(unauthorized, HttpStatusCode.Unauthorized);

        var wrongUser = Fixture.BuildScimClient(null);
        _ = wrongUser.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        _ = wrongUser.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer unrelated");
        var forbidden = await wrongUser.GetAsync("/scim/Users");
        await ShouldBeScimError(forbidden, HttpStatusCode.Forbidden);
        forbidden.Headers.WwwAuthenticate.ShouldBeEmpty("the host scheme ignores the bearer header, so no bearer challenge applies");

        var allowed = Fixture.BuildScimClient(null);
        _ = allowed.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "allowed");
        (await allowed.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ShouldKeepBareStatusCodesOnHostEndpointsOutsideScim()
    {
        Fixture.ConfigureServices = services => _ = services.AddAuthorizationBuilder()
            .AddPolicy("HostAuthenticated", p => p.AddAuthenticationSchemes("DuendeScimBearer").RequireAuthenticatedUser())
            .AddPolicy("HostNever", p => p.AddAuthenticationSchemes("DuendeScimBearer").RequireClaim("never"));
        Fixture.ConfigureEndpoints = endpoints =>
        {
            _ = endpoints.MapGet("/host/authenticated", () => "ok").RequireAuthorization("HostAuthenticated");
            _ = endpoints.MapGet("/host/never", () => "ok").RequireAuthorization("HostNever");
        };
        await Fixture.InitializeAsync();

        var anonymous = Fixture.BuildScimClient(null);
        var unauthorized = await anonymous.GetAsync("/host/authenticated");
        unauthorized.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unauthorized.Content.Headers.ContentType.ShouldBeNull();
        (await unauthorized.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();

        var authenticated = Fixture.BuildScimClient(null);
        authenticated.SetBearerToken(ScimFixture.CreateAccessToken("scim"));
        var forbidden = await authenticated.GetAsync("/host/never");
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        forbidden.Content.Headers.ContentType.ShouldBeNull();
        (await forbidden.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ShouldRunScopedHostResultHandlerRegisteredBeforeUserManagementAndStillReturnScimError()
    {
        Fixture.ConfigureServices = services =>
            _ = services.AddScoped<IAuthorizationMiddlewareResultHandler, StampingResultHandler>();
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var first = await client.GetAsync("/scim/Users");
        var second = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(first, HttpStatusCode.Unauthorized);
        await ShouldBeScimError(second, HttpStatusCode.Unauthorized);
        var firstStamp = first.Headers.GetValues(StampingResultHandler.HeaderName).Single();
        var secondStamp = second.Headers.GetValues(StampingResultHandler.HeaderName).Single();
        firstStamp.ShouldNotBe(secondStamp);
    }

    [Fact]
    public async Task ShouldAddInsufficientScopeChallengeOn403WhenPolicySchemeForwardsToJwtBearer()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "ForwardedPolicy";
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddPolicyScheme("HostPolicyScheme", null, o => o.ForwardDefault = "DuendeScimBearer");
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("ForwardedPolicy", policy => policy
                    .AddAuthenticationSchemes("HostPolicyScheme")
                    .RequireClaim("scope", "scim"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Single().ToString().ShouldBe("Bearer error=\"insufficient_scope\"");
    }

    [Fact]
    public async Task Host_result_handler_body_under_response_buffering_is_left_unchanged()
    {
        Fixture.ConfigureServices = services =>
            _ = services.AddSingleton<IAuthorizationMiddlewareResultHandler>(new BodyWritingResultHandler());
        Fixture.ConfigureBeforeAuthorization = app => app.Use(async (context, next) =>
        {
            var original = context.Response.Body;
            using var buffer = new MemoryStream();
            context.Response.Body = buffer;
            try
            {
                await next();
            }
            finally
            {
                context.Response.Body = original;
                buffer.Position = 0;
                await buffer.CopyToAsync(original);
            }
        });
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);

        var response = await client.GetAsync("/scim/Users");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("text/plain");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(BodyWritingResultHandler.Body);
    }

    [Fact]
    public async Task Invalid_bearer_token_next_to_host_scheme_sign_in_gets_no_insufficient_scope_on_403()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = HostSchemePolicyName;
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null);
            _ = services.AddAuthorizationBuilder()
                .AddPolicy(HostSchemePolicyName, policy => policy
                    .AddAuthenticationSchemes(HostSchemeName, "DuendeScimBearer")
                    .RequireClaim("allowed"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer garbage");

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ShouldBeEmpty("the bearer token was invalid, so its scope is not the reason for the 403");
    }

    [Fact]
    public async Task Forward_default_selector_is_not_called_after_the_forbid()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "SelectorPolicy";
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddPolicyScheme("HostSelectorScheme", null, o => o.ForwardDefaultSelector = ctx =>
                    ctx.Response.StatusCode == StatusCodes.Status403Forbidden
                        ? throw new InvalidOperationException("selector called after the forbid")
                        : "DuendeScimBearer");
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("SelectorPolicy", policy => policy
                    .AddAuthenticationSchemes("HostSelectorScheme")
                    .RequireClaim("scope", "scim"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Forbid_forwarded_to_jwt_bearer_runs_no_bearer_callbacks_and_returns_403()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "ForwardingPolicy";
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null)
                .AddPolicyScheme("HostForwardingScheme", null, o =>
                {
                    o.ForwardAuthenticate = HostSchemeName;
                    o.ForwardForbid = "DuendeScimBearer";
                });
            _ = services.PostConfigure<JwtBearerOptions>("DuendeScimBearer", o => o.Events.OnMessageReceived =
                _ => throw new InvalidOperationException("bearer callback ran"));
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("ForwardingPolicy", policy => policy
                    .AddAuthenticationSchemes("HostForwardingScheme")
                    .RequireClaim("allowed"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer anything");

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "forbidden-user" };
        var response = await client.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Bearer_scheme_forwarding_authentication_gets_no_insufficient_scope_on_403()
    {
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null);
            _ = services.PostConfigure<JwtBearerOptions>("DuendeScimBearer", o => o.ForwardAuthenticate = HostSchemeName);
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer garbage");

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "forbidden-user" };
        var response = await client.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload));

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ShouldBeEmpty("the bearer token was never validated");
    }

    [Fact]
    public async Task Bearer_token_rejected_by_host_token_validated_callback_gets_no_insufficient_scope_on_403()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = HostSchemePolicyName;
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null);
            _ = services.Configure<JwtBearerOptions>("DuendeScimBearer", o => o.Events.OnTokenValidated =
                context =>
                {
                    context.Fail("rejected by host");
                    return Task.CompletedTask;
                });
            _ = services.AddAuthorizationBuilder()
                .AddPolicy(HostSchemePolicyName, policy => policy
                    .AddAuthenticationSchemes(HostSchemeName, "DuendeScimBearer")
                    .RequireClaim("allowed"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ShouldBeEmpty("the host rejected the bearer token");
    }

    private const string OwnBearerSchemeName = "MyScimBearer";

#pragma warning disable IDE0022 // Use expression body for method: a block body is required so a begin-snippet/end-snippet pair can wrap only the statements, not the signature.
    private static void AddOwnBearerScheme(IServiceCollection services)
    {
        // begin-snippet: scim-own-bearer-insufficient-scope
        _ = services.AddAuthentication()
            .AddJwtBearer("MyScimBearer", options =>
            {
                // Marks identities built from a token this scheme validated itself
                options.TokenValidationParameters.AuthenticationType = "MyScimBearer";

                // ASP.NET Core's JWT bearer handler sends no WWW-Authenticate header with a 403
                options.Events.OnForbidden = context =>
                {
                    var tokenValidated = context.HttpContext.User.Identities.Any(identity =>
                        identity is { IsAuthenticated: true, AuthenticationType: "MyScimBearer" });
                    if (tokenValidated)
                    {
                        // Append, so a challenge another scheme in the policy already set is kept
                        context.Response.Headers.Append(HeaderNames.WWWAuthenticate, "Bearer error=\"insufficient_scope\"");
                    }

                    return Task.CompletedTask;
                };
            });
        // end-snippet
    }
#pragma warning restore IDE0022

    [Fact]
    public async Task Own_jwt_bearer_scheme_sends_insufficient_scope_from_its_forbidden_event()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "OwnBearerPolicy";
        Fixture.ConfigureServices = services =>
        {
            AddOwnBearerScheme(services);
            _ = services.PostConfigure<JwtBearerOptions>(OwnBearerSchemeName, ScimFixture.UseTestTokenValidation);
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("OwnBearerPolicy", policy => policy
                    .AddAuthenticationSchemes(OwnBearerSchemeName)
                    .RequireClaim("scope", "scim"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Single().ToString().ShouldBe("Bearer error=\"insufficient_scope\"");
    }

    [Fact]
    public async Task Own_jwt_bearer_scheme_sends_no_insufficient_scope_for_an_invalid_token_next_to_a_host_sign_in()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "OwnBearerPolicy";
        Fixture.ConfigureServices = services =>
        {
            AddOwnBearerScheme(services);
            _ = services.PostConfigure<JwtBearerOptions>(OwnBearerSchemeName, ScimFixture.UseTestTokenValidation);
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, HostSchemeHandler>(HostSchemeName, null);
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("OwnBearerPolicy", policy => policy
                    .AddAuthenticationSchemes(HostSchemeName, OwnBearerSchemeName)
                    .RequireClaim("allowed"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("X-Host-User", "other");
        _ = client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer garbage");

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ShouldBeEmpty("the bearer token was invalid, so its scope is not the reason for the 403");
    }

    [Fact]
    public async Task Own_jwt_bearer_scheme_keeps_another_schemes_challenge_on_403()
    {
        Fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = "OwnBearerPolicy";
        Fixture.ConfigureServices = services =>
        {
            AddOwnBearerScheme(services);
            _ = services.PostConfigure<JwtBearerOptions>(OwnBearerSchemeName, ScimFixture.UseTestTokenValidation);
            _ = services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, ChallengingForbidHandler>(HostSchemeName, null);
            _ = services.AddAuthorizationBuilder()
                .AddPolicy("OwnBearerPolicy", policy => policy
                    .AddAuthenticationSchemes(HostSchemeName, OwnBearerSchemeName)
                    .RequireClaim("scope", "scim"));
        };
        await Fixture.InitializeAsync();
        var client = Fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));

        var response = await client.GetAsync("/scim/Users");

        await ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Select(h => h.ToString())
            .ShouldBe([ChallengingForbidHandler.Challenge, "Bearer error=\"insufficient_scope\""]);
    }

    public async ValueTask DisposeAsync() => await Fixture.DisposeAsync();

    private sealed class BodyWritingResultHandler : IAuthorizationMiddlewareResultHandler
    {
        internal const string Body = "host-body";

        public async Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            if (authorizeResult.Succeeded)
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "text/plain";
            await context.Response.WriteAsync(Body);
        }
    }

    private const string HostSchemePolicyName = "CustomSchemePolicy";
    private const string HostSchemeName = "HostScheme";

    private sealed class HostSchemeHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Host-User", out var user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = user == "allowed" ? [new Claim("allowed", "yes")] : Array.Empty<Claim>();
            var identity = new ClaimsIdentity(claims, HostSchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), HostSchemeName)));
        }
    }

    private sealed class ChallengingForbidHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        internal const string Challenge = "Custom realm=\"host\"";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.NoResult());

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            Response.Headers.Append(HeaderNames.WWWAuthenticate, Challenge);
            return Task.CompletedTask;
        }
    }

    private sealed class StampingResultHandler : IAuthorizationMiddlewareResultHandler
    {
        internal const string HeaderName = "X-Host-Handler";

        private readonly string _instanceId = Guid.NewGuid().ToString();
        private readonly AuthorizationMiddlewareResultHandler _default = new();

        public Task HandleAsync(
            RequestDelegate next,
            HttpContext context,
            AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult)
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[HeaderName] = _instanceId;
                return Task.CompletedTask;
            });
            return _default.HandleAsync(next, context, policy, authorizeResult);
        }
    }
}

// Gap 2: Custom AuthorizationPolicyName end-to-end

public sealed class ScimCustomPolicyAuthorizationTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string CustomPolicyName = "CustomScimPolicy";
    private const string RequiredClaimType = "custom_claim";

    [Fact]
    public async Task ShouldReturn401WithCustomPolicyWhenNoToken()
    {
        var fixture = CreateFixtureWithCustomPolicy(output, serverFixture);
        await fixture.InitializeAsync();
        var client = fixture.BuildScimClient(null);

        var response = await client.GetAsync("/scim/Users");

        await ScimAuthorizationTests.ShouldBeScimError(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ShouldReturn403WithCustomPolicyWhenMissingRequiredClaim()
    {
        var fixture = CreateFixtureWithCustomPolicy(output, serverFixture);
        await fixture.InitializeAsync();

        // Standard SCIM token has scope claims but not the custom_claim required by the policy
        var client = fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateAccessToken("scim"));

        var response = await client.GetAsync("/scim/Users");

        await ScimAuthorizationTests.ShouldBeScimError(response, HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.Single().ToString().ShouldBe("Bearer error=\"insufficient_scope\"");
    }

    [Fact]
    public async Task ShouldReturn200WithCustomPolicyWhenRequiredClaimPresent()
    {
        var fixture = CreateFixtureWithCustomPolicy(output, serverFixture);
        await fixture.InitializeAsync();

        var client = fixture.BuildScimClient(null);
        client.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(
            new Claim("scope", "scim"),
            new Claim(RequiredClaimType, "allowed")));

        var response = await client.GetAsync("/scim/Users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public async ValueTask DisposeAsync()
    {
        if (_fixture is not null)
        {
            await _fixture.DisposeAsync();
        }
    }

    private ScimFixture? _fixture;

    private ScimFixture CreateFixtureWithCustomPolicy(ITestOutputHelper testOutput, WebServerFixture server)
    {
        var fixture = new ScimFixture(testOutput, server);

        fixture.ConfigureScimAuthOptions = opts => opts.AuthorizationPolicyName = CustomPolicyName;

        fixture.ConfigureServices = services =>
        {
            _ = services.AddAuthorizationBuilder()
                .AddPolicy(CustomPolicyName, policy => policy
                    .RequireClaim(RequiredClaimType));
        };

        _fixture = fixture;
        return fixture;
    }
}

// Separate ReadAuthorizationPolicyName / WriteAuthorizationPolicyName

public sealed class ScimReadWritePolicyAuthorizationTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private const string RequiredClaimType = "custom_claim";

    public async ValueTask DisposeAsync()
    {
        if (_fixture is not null)
        {
            await _fixture.DisposeAsync();
        }
    }

    private ScimFixture? _fixture;

    [Fact]
    public async Task OnlyReadPolicyName_ReadsUseCustomPolicy_WritesStillNeedScope()
    {
        const string readPolicyName = "CustomReadPolicy";
        var fixture = CreateFixture(output, serverFixture, opts => opts.ReadAuthorizationPolicyName = readPolicyName,
            (builder, _) => builder.AddPolicy(readPolicyName, p => p.RequireClaim(RequiredClaimType)));
        await fixture.InitializeAsync();

        // Reads (including .search) use the custom read policy: the "scim" scope alone is not enough.
        var noClaimClient = fixture.BuildScimClient(null);
        noClaimClient.SetBearerToken(ScimFixture.CreateAccessToken("scim"));
        (await noClaimClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var customClaimClient = fixture.BuildScimClient(null);
        customClaimClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(RequiredClaimType, "allowed")));
        (await customClaimClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var searchPayload = new { schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn } };
        (await customClaimClient.PostAsync("/scim/Users/.search", ScimHttpClient.ScimJsonContent(searchPayload)))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // Writes still use the built-in scope-based policy.
        var writeClient = fixture.BuildScimClient(null);
        writeClient.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));
        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "forbidden-user" };
        (await writeClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var scimScopeClient = fixture.BuildScimClient(null);
        scimScopeClient.SetBearerToken(ScimFixture.CreateAccessToken("scim"));
        (await scimScopeClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task OnlyWritePolicyName_WritesUseCustomPolicy_ReadsStillNeedScope()
    {
        const string writePolicyName = "CustomWritePolicy";
        var fixture = CreateFixture(output, serverFixture, opts => opts.WriteAuthorizationPolicyName = writePolicyName,
            (builder, _) => builder.AddPolicy(writePolicyName, p => p.RequireClaim(RequiredClaimType)));
        await fixture.InitializeAsync();

        // Reads use the built-in scope-based policy.
        var readClient = fixture.BuildScimClient(null);
        readClient.SetBearerToken(ScimFixture.CreateAccessToken("scim.read"));
        (await readClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Writes (including /Bulk) use the custom write policy: the "scim" scope alone is not enough.
        var noClaimClient = fixture.BuildScimClient(null);
        noClaimClient.SetBearerToken(ScimFixture.CreateAccessToken("scim"));
        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "forbidden-user" };
        (await noClaimClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var bulkPayload = new
        {
            schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
            Operations = Array.Empty<object>()
        };
        (await noClaimClient.PostAsync(ScimHttpClient.BulkRoute, ScimHttpClient.ScimJsonContent(bulkPayload)))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var customClaimClient = fixture.BuildScimClient(null);
        customClaimClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(RequiredClaimType, "allowed")));
        (await customClaimClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task BothPolicyNamesSet_EachEndpointUsesItsOwnPolicy()
    {
        const string readPolicyName = "CustomReadPolicy2";
        const string writePolicyName = "CustomWritePolicy2";
        const string readClaim = "read_claim";
        const string writeClaim = "write_claim";

        // begin-snippet: scim-read-write-policy-names
        void ConfigureScimOAuth(ScimOAuthOptions opts)
        {
            // A read gets POST .../.search as well as GET. A write is POST, PUT, PATCH, DELETE,
            // and POST /Bulk. Each side falls back to AuthorizationPolicyName, then to the
            // built-in DuendeScimRead/DuendeScimWrite policy, when its own name isn't set.
            opts.ReadAuthorizationPolicyName = readPolicyName;
            opts.WriteAuthorizationPolicyName = writePolicyName;
        }

        void ConfigurePolicies(Microsoft.AspNetCore.Authorization.AuthorizationBuilder builder, IServiceCollection _)
        {
            builder.AddPolicy(readPolicyName, p => p.RequireClaim(readClaim));
            builder.AddPolicy(writePolicyName, p => p.RequireClaim(writeClaim));
        }
        // end-snippet

        var fixture = CreateFixture(output, serverFixture, ConfigureScimOAuth, ConfigurePolicies);
        await fixture.InitializeAsync();

        var readClient = fixture.BuildScimClient(null);
        readClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(readClaim, "allowed")));
        (await readClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "write-test-user" };
        (await readClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var writeClient = fixture.BuildScimClient(null);
        writeClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(writeClaim, "allowed")));
        (await writeClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await writeClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SpecificNamePlusSharedName_SpecificWinsOnItsSide_SharedWinsOnTheOther()
    {
        const string sharedPolicyName = "SharedPolicy";
        const string readPolicyName = "SpecificReadPolicy";
        const string sharedClaim = "shared_claim";
        const string readClaim = "specific_read_claim";
        var fixture = CreateFixture(
            output,
            serverFixture,
            opts =>
            {
                opts.AuthorizationPolicyName = sharedPolicyName;
                opts.ReadAuthorizationPolicyName = readPolicyName;
            },
            (builder, _) =>
            {
                builder.AddPolicy(sharedPolicyName, p => p.RequireClaim(sharedClaim));
                builder.AddPolicy(readPolicyName, p => p.RequireClaim(readClaim));
            });
        await fixture.InitializeAsync();

        // Reads: the specific read policy wins, not the shared one.
        var sharedClaimClient = fixture.BuildScimClient(null);
        sharedClaimClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(sharedClaim, "allowed")));
        (await sharedClaimClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var readClaimClient = fixture.BuildScimClient(null);
        readClaimClient.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(new Claim(readClaim, "allowed")));
        (await readClaimClient.GetAsync("/scim/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Writes: no specific write policy is set, so the shared policy applies.
        var payload = new { schemas = new[] { ScimHttpClient.UserSchemaUrn }, userName = "write-test-user" };
        (await readClaimClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await sharedClaimClient.PostAsync("/scim/Users", ScimHttpClient.ScimJsonContent(payload)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    private ScimFixture CreateFixture(
        ITestOutputHelper testOutput,
        WebServerFixture server,
        Action<ScimOAuthOptions> configureOptions,
        Action<Microsoft.AspNetCore.Authorization.AuthorizationBuilder, IServiceCollection> configurePolicies)
    {
        var fixture = new ScimFixture(testOutput, server);

        fixture.ConfigureScimAuthOptions = configureOptions;

        fixture.ConfigureServices = services =>
        {
            var builder = services.AddAuthorizationBuilder();
            configurePolicies(builder, services);
        };

        _fixture = fixture;
        return fixture;
    }
}
