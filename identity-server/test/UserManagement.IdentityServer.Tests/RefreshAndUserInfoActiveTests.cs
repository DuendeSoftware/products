// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Duende.UserManagement;
using Duende.UserManagement.Authentication.External;
using Duende.UserManagement.TestIsolation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IdentityServer8.UnitTests;

/// <summary>
/// After IUserAdmin.TrySetIsActiveAsync(false), a refresh token grant must fail and userinfo
/// must reject the access token; reactivation restores both.
/// </summary>
public sealed class RefreshAndUserInfoActiveTests(WebServerFixture testServer) : IAsyncDisposable
{
    private KestrelBasedTestServer _identityServer = null!;
    private KestrelBasedTestServer _clientApp = null!;
    private static Ct Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deactivating_a_user_fails_refresh_and_userinfo_reactivating_restores_both()
    {
        _clientApp = SetupClientApp();
        _identityServer = SetupIdentityServer(webapp =>
        {
            _ = webapp.MapGet("/account/login",
                async (HttpContext c, IExternalAuthenticator externalAuthenticator) =>
                {
                    var address = new ExternalAuthenticatorAddress(
                        ExternalAuthenticatorName.Create("test-ext"),
                        EmailAddress.Create("test@example.com"));
                    var authResult = (await externalAuthenticator.TryAuthenticateAsync(address, Ct))
                        .ShouldBeOfType<ExternalAuthenticationResult.Success>();

                    await c.SignInAsync(new IdentityServerUser(authResult.UserSubjectId.Value));

                    var returnUrl = c.Request.Query["returnUrl"].FirstOrDefault() ?? "/";
                    c.Response.Redirect(returnUrl);
                });
        });

        await _identityServer.StartAsync();
        await _clientApp.StartAsync();
        await _identityServer.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(Ct);

        var client = _clientApp.CreateClient(allowAutoRedirect: true);

        // 1. Sign in; the client app saves access_token and refresh_token on the cookie.
        var loginResult = await client.GetAsync("/login");
        loginResult.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 2. While active, both refresh and userinfo succeed.
        (await client.GetAsync("/refresh")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/userinfo")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // 3. Deactivate the user directly through the admin API.
        var subjectId = await GetSignedInSubjectIdAsync(client);
        var userAdmin = _identityServer.GetRequiredService<IUserAdmin>();
        (await userAdmin.TrySetIsActiveAsync(subjectId, false, Ct)).ShouldBeTrue();

        // 4. Refresh now fails, and userinfo rejects the still-valid access token.
        (await client.GetAsync("/refresh")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync("/userinfo")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // 5. Reactivating restores both.
        (await userAdmin.TrySetIsActiveAsync(subjectId, true, Ct)).ShouldBeTrue();
        (await client.GetAsync("/refresh")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/userinfo")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<UserSubjectId> GetSignedInSubjectIdAsync(HttpClient client)
    {
        var response = await client.GetAsync("/whoami");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var sub = await response.Content.ReadAsStringAsync();
        return UserSubjectId.Create(sub);
    }

    private KestrelBasedTestServer SetupIdentityServer(Action<WebAppWrapper> configureWebApp)
    {
        var identityServer = new KestrelBasedTestServer(
            serverName: "identity-server",
            fixture: testServer,
            output: TestContext.Current.TestOutputHelper!,
            configureServices: services =>
            {
                _ = services.AddLogging(logging => logging.AddXUnit(TestContext.Current.TestOutputHelper!));
                _ = services.AddIdentityServer(opt => { opt.UserInteraction.LoginUrl = "/account/login"; })
                    .AddStorage(x => x.AddSqliteInMemory())
                    .AddConfigurationStorage()
                    .AddOperationalStorage()
                    .AddUserManagement(users => { })
                    .AddInMemoryIdentityResources([
                        new IdentityResources.OpenId(),
                        new IdentityResources.Profile()
                    ])
                    .AddInMemoryClients([
                        new Client
                        {
                            ClientId = "test-client",
                            ClientSecrets = [new Secret("secret".Sha256())],
                            AllowedGrantTypes = GrantTypes.Code,
                            RequirePkce = true,
                            AllowOfflineAccess = true,
                            RefreshTokenUsage = TokenUsage.ReUse,
                            RedirectUris = { _clientApp.BuildUrl("signin-oidc").ToString() },
                            PostLogoutRedirectUris = { _clientApp.BuildUrl("signout-callback-oidc").ToString() },
                            FrontChannelLogoutUri = _clientApp.BuildUrl("signout-oidc").ToString(),
                            AllowedScopes =
                            {
                                IdentityServerConstants.StandardScopes.OpenId,
                                IdentityServerConstants.StandardScopes.Profile,
                                IdentityServerConstants.StandardScopes.OfflineAccess
                            }
                        }
                    ]);
            },
            configurePipeline: webapp =>
            {
                _ = webapp.Use(async (c, n) =>
                {
                    try
                    {
                        await n();
                    }
                    catch (Exception ex)
                    {
#pragma warning disable CA1848 // Use the LoggerMessage delegates
                        c.RequestServices.GetRequiredService<ILogger<RefreshAndUserInfoActiveTests>>().LogError(ex, "An error occurred");
#pragma warning restore CA1848
                        throw;
                    }
                });

                _ = webapp.UseIdentityServer();
                configureWebApp(webapp);
            });

        return identityServer;
    }

    private KestrelBasedTestServer SetupClientApp() =>
        new(
            serverName: "client-server",
            fixture: testServer,
            output: TestContext.Current.TestOutputHelper!,
            configureServices: services =>
            {
                _ = services.AddLogging(logging => logging.AddXUnit(TestContext.Current.TestOutputHelper!));
                _ = services.AddAuthentication(opt =>
                    {
                        opt.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                        opt.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                    })
                    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
                    .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
                    {
                        options.Authority = _identityServer.BaseAddress.ToString();
                        options.ClientId = "test-client";
                        options.ClientSecret = "secret";
                        options.ResponseType = "code";
                        options.ResponseMode = "query";
                        options.MapInboundClaims = false;
                        options.SaveTokens = true;
                        options.DisableTelemetry = true;
                        options.Scope.Add("offline_access");
                    });
            },
            configurePipeline: webapp =>
            {
                _ = webapp.Use(async (c, n) =>
                {
                    try
                    {
                        await n();
                    }
                    catch (Exception ex)
                    {
#pragma warning disable CA1848 // Use the LoggerMessage delegates
                        c.RequestServices.GetRequiredService<ILogger<RefreshAndUserInfoActiveTests>>().LogError(ex, "An error occurred in the client app");
#pragma warning restore CA1848
                        throw;
                    }
                });

                _ = webapp.MapGet("/", () => "Ok");
                _ = webapp.MapGet(
                    "/login",
                    async httpContext =>
                        await httpContext.ChallengeAsync(new AuthenticationProperties { RedirectUri = "/" }));

                _ = webapp.MapGet("/whoami", async httpContext =>
                {
                    var sub = httpContext.User.FindFirst("sub")?.Value;
                    await httpContext.Response.WriteAsync(sub ?? "");
                });

                // Uses the back-channel token endpoint directly — not through the OIDC
                // middleware's own refresh handling — so a failure surfaces as a plain HTTP status.
                _ = webapp.MapGet("/refresh", async httpContext =>
                {
                    var refreshToken = await httpContext.GetTokenAsync("refresh_token");
                    using var backchannel = _identityServer.CreateClient();
                    var response = await backchannel.PostAsync("/connect/token", new FormUrlEncodedContent(
                        new Dictionary<string, string>
                        {
                            ["grant_type"] = "refresh_token",
                            ["client_id"] = "test-client",
                            ["client_secret"] = "secret",
                            ["refresh_token"] = refreshToken ?? ""
                        }));
                    httpContext.Response.StatusCode = (int)response.StatusCode;
                });

                _ = webapp.MapGet("/userinfo", async httpContext =>
                {
                    var accessToken = await httpContext.GetTokenAsync("access_token");
                    using var backchannel = _identityServer.CreateClient();
                    using var request = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
                    var response = await backchannel.SendAsync(request);
                    httpContext.Response.StatusCode = (int)response.StatusCode;
                });
            });

    public async ValueTask DisposeAsync()
    {
        await _identityServer.DisposeAsync();
        await _clientApp.DisposeAsync();
    }
}
