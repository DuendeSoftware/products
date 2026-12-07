// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.IdentityServer.DataExtensions.Internal;
using Duende.IdentityServer.DataExtensions.Internal.Storage;
using Duende.Platform.UserManagement.Scim.Groups;
using Duende.Storage;
using Duende.Storage.Internal;
using Duende.Storage.Internal.Operations;
using Duende.Storage.Internal.Querying.SearchFields;
using Duende.Storage.Schema;
using Duende.Storage.Sqlite;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Internal.Storage;
using Duende.UserManagement.Membership;
using Duende.UserManagement.Profiles;
using Duende.UserManagement.Profiles.Internal.Storage;
using Duende.UserManagement.Scim;
using Duende.UserManagement.TestIsolation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using ProfileSubjectKey = Duende.UserManagement.Profiles.Internal.Storage.UserSubjectIdDskV1;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimFixture : IAsyncDisposable
{
    private const string TestIssuer = "https://test-issuer";
    private const string TestAudience = "urn:duende:scim";

    private static readonly byte[] SigningKeyBytes = Encoding.UTF8.GetBytes("ThisIsATestSigningKeyWith32Bytes");
    private static readonly SymmetricSecurityKey SigningKey = new(SigningKeyBytes);

    private readonly ITestOutputHelper _output;
    private readonly WebServerFixture _serverFixture;
    private KestrelBasedTestServer? _server;
    public ScimHttpClient Client { get; private set; } = null!;
    public ScimGroupHttpClient GroupClient { get; private set; } = null!;

    public IUserProfileAdmin UserProfileAdmin { get; private set; } = null!;
    public IUserAdmin UserAdmin { get; private set; } = null!;
    public ISchemaAdmin UserSchemaAdmin { get; private set; } = null!;
    public IGroupAdmin GroupAdmin { get; private set; } = null!;
    public IMembershipAdmin MembershipAdmin { get; private set; } = null!;
    public IUserAuthenticatorsAdmin AuthenticatorsAdmin { get; private set; } = null!;
    public IServiceProvider Services => _server!.Services;

    public Action<IServiceCollection> ConfigureServices { get; set; } = s => { };
    public Action<IUserManagementBuilder> ConfigurePlatform { get; set; } = s => { };
    public Action<ScimEndpointOptions> ConfigureScimOptions { get; set; } = s => { };
    public Action<ScimOptions> ConfigureScimCapabilities { get; set; } = s => { };

    public Action<IEndpointRouteBuilder> ConfigureEndpoints { get; set; } = e => { };

    public Action<IApplicationBuilder> ConfigureBeforeAuthorization { get; set; } = a => { };

    public Action<ScimOAuthOptions> ConfigureScimAuthOptions { get; set; } = s => { };

    public Action<Exception>? OnUnhandledException { get; set; }

    public ScimFixture(
        ITestOutputHelper output,
        WebServerFixture serverFixture)
    {
        _output = output;
        _serverFixture = serverFixture;
    }

    public async ValueTask InitializeAsync()
    {
        var dbId = Guid.NewGuid();

        _server = new KestrelBasedTestServer(
            "scim",
            _serverFixture,
            _output,
            configureServices: services =>
            {
                ConfigureServices(services);
                _ = services.AddAuthentication();
                _ = services.AddStorageInternal(x => x.AddSqliteInMemory());
                // These tests create their profile schema at runtime through ISchemaAdmin.
                services.AddDynamicSchemaStorage();
                _ = services.AddIdentityServerBuilder().AddUserManagement(StorageInstanceId.Default, users =>
                {
                    // EnableScim registers the SCIM module (scheme, policies, endpoints)

                    _ = users.EnableScim(x => ConfigureScimCapabilities(x), x => ConfigureScimOptions(x));
                    _ = users.ConfigureScimOAuth(x =>
                    {
                        x.Authority = TestIssuer;
                        x.RequireHttpsMetadata = false;
                        ConfigureScimAuthOptions(x);
                    });

                    ConfigurePlatform(users);
                });

                // Post-configure the JWT bearer handler to use a symmetric key (no OIDC discovery)
                _ = services.AddSingleton<IPostConfigureOptions<JwtBearerOptions>, TestJwtBearerPostConfigureOptions>();
            },
            configurePipeline: app =>
            {
                _ = app.Use(async (c, n) =>
                {
                    try
                    {
                        await n();
                    }
                    catch (Exception ex)
                    {
                        OnUnhandledException?.Invoke(ex);
                        _output.WriteLine("Unhandled exception: {0}", ex);
                        throw;
                    }
                });

                ConfigureBeforeAuthorization(app);
                _ = app.UseAuthorization();

                _ = app.MapScim();
                ConfigureEndpoints(app);
            }
        );

        await _server.StartAsync();

        await _server.Services.GetRequiredService<IStorageInstanceSchema>().MigrateAsync(TestContext.Current.CancellationToken);

        UserProfileAdmin = _server.Services.GetRequiredService<IUserProfileAdmin>();
        UserAdmin = _server.Services.GetRequiredService<IUserAdmin>();
        UserSchemaAdmin = _server.Services.GetRequiredService<ISchemaAdmin>();
        GroupAdmin = _server.Services.GetRequiredService<IGroupAdmin>();
        MembershipAdmin = _server.Services.GetRequiredService<IMembershipAdmin>();
        AuthenticatorsAdmin = _server.Services.GetRequiredService<IUserAuthenticatorsAdmin>();

        Client = BuildScimClient(null);
        Client.SetBearerToken(CreateAccessToken("scim"));
        GroupClient = BuildScimGroupClient(null);
        GroupClient.SetBearerToken(CreateAccessToken("scim"));

        // userName is always stored as a profile attribute; register with uniqueness
        await RegisterAttributeDefinitionAsync("username", ScalarDataType.String, "User login name", isUnique: true);
    }

    public ScimHttpClient BuildScimClient(string? customRoute)
    {
#pragma warning disable CA2000 // HttpMessageHandler is owned by the ScimHttpClient and will be disposed when the client is disposed
        var handler = TestIsolationService.CreateHandler(allowAutoRedirect: false);
#pragma warning restore CA2000
        var baseAddress = _server!.BaseAddress;
        return customRoute == null
            ? new ScimHttpClient(handler, baseAddress)
            : new ScimHttpClient(handler, baseAddress, customRoute);
    }

    public ScimGroupHttpClient BuildScimGroupClient(string? customRoute)
    {
#pragma warning disable CA2000 // HttpMessageHandler is owned by the ScimGroupHttpClient and will be disposed when the client is disposed
        var handler = TestIsolationService.CreateHandler(allowAutoRedirect: false);
#pragma warning restore CA2000
        var baseAddress = _server!.BaseAddress;
        return customRoute == null
            ? new ScimGroupHttpClient(handler, baseAddress)
            : new ScimGroupHttpClient(handler, baseAddress, customRoute);
    }

    /// <summary>
    /// Creates a user profile via the SCIM Users endpoint and returns the user's subject ID.
    /// </summary>
    public async Task<string> CreateUserAsync(string userName)
    {
        var (response, body) = await Client.CreateUserAsync(userName);
        _ = response.EnsureSuccessStatusCode();
        return ScimHttpClient.GetUserId(body);
    }

    /// <summary>
    /// Mints a signed JWT access token for testing SCIM endpoint authentication.
    /// </summary>
    public static string CreateAccessToken(params string[] scopes) =>
        CreateAccessToken(TestIssuer, TestAudience, SigningKey, TimeSpan.FromHours(1), scopes);

    public static string CreateAccessTokenForCaller(string callerId, params string[] scopes) =>
        CreateAccessToken(TestIssuer, TestAudience, SigningKey, TimeSpan.FromHours(1), callerId, scopes);

    /// <summary>
    /// Mints a signed JWT access token with explicit parameters for negative-path tests.
    /// </summary>
    public static string CreateAccessToken(
        string issuer,
        string audience,
        SecurityKey signingKey,
        TimeSpan lifetime,
        params string[] scopes) =>
        CreateAccessToken(issuer, audience, signingKey, lifetime, null, scopes);

    private static string CreateAccessToken(
        string issuer,
        string audience,
        SecurityKey signingKey,
        TimeSpan lifetime,
        string? callerId,
        string[] scopes)
    {
        var claims = new List<Claim>();
        foreach (var scope in scopes)
        {
            claims.Add(new Claim("scope", scope));
        }

        if (callerId is not null)
        {
            claims.Add(new Claim("client_id", callerId));
        }

        var now = DateTime.UtcNow;
        var expires = now + lifetime;
        var notBefore = lifetime < TimeSpan.Zero ? expires.AddHours(-1) : now;
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: notBefore,
            expires: expires,
            signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Creates a token signed with a different key (for invalid-signature tests).
    /// </summary>
    public static string CreateTokenWithWrongSignature(params string[] scopes)
    {
        var wrongKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("ADifferentKeyThatIsAlso32Bytes!!"));
        return CreateAccessToken(TestIssuer, TestAudience, wrongKey, TimeSpan.FromHours(1), scopes);
    }

    /// <summary>
    /// Creates an expired token (for expired-token tests).
    /// </summary>
    public static string CreateExpiredToken(params string[] scopes) =>
        CreateAccessToken(TestIssuer, TestAudience, SigningKey, TimeSpan.FromHours(-1), scopes);

    /// <summary>
    /// Creates a token with the wrong audience (for audience-validation tests).
    /// </summary>
    public static string CreateTokenWithWrongAudience(params string[] scopes) =>
        CreateAccessToken(TestIssuer, "wrong-audience", SigningKey, TimeSpan.FromHours(1), scopes);

    /// <summary>
    /// Creates a token with arbitrary claims (for custom-policy tests).
    /// </summary>
    public static string CreateTokenWithCustomClaims(params Claim[] claims)
    {
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now + TimeSpan.FromHours(1),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Creates a token with a space-delimited scope claim (single claim, multiple scopes).
    /// </summary>
    public static string CreateTokenWithSpaceDelimitedScopes(params string[] scopes)
    {
        var scopeValue = string.Join(' ', scopes);
        var claims = new List<Claim> { new("scope", scopeValue) };

        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: TestIssuer,
            audience: TestAudience,
            claims: claims,
            notBefore: now,
            expires: now + TimeSpan.FromHours(1),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>
    /// Registers a custom schema attribute via the admin API.
    /// Must be called after <see cref="InitializeAsync"/>.
    /// </summary>
    public async Task RegisterAttributeDefinitionAsync(
        string name,
        ScalarDataType dataType,
        string description,
        bool isUnique = false) =>
        await RegisterAttributeDefinitionAsync(name, dataType, description, isUnique, isRequired: false);

    public async Task RegisterAttributeDefinitionAsync(
        string name,
        ScalarDataType dataType,
        string description,
        bool isUnique,
        bool isRequired)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddDefinitionAsync(
            new AttributeDefinition
            {
                Code = AttributeCode.Create(name),
                AttributeType = new ScalarAttributeType(dataType),
                Description = AttributeDescription.Create(description),
                IsUnique = isUnique,
                IsRequired = isRequired
            },
            ct);
    }

    /// <summary>
    /// Registers a custom schema attribute via the admin API using any <see cref="AttributeType"/>.
    /// Must be called after <see cref="InitializeAsync"/>.
    /// </summary>
    public async Task RegisterComplexAttributeDefinitionAsync(
        string name,
        AttributeType attributeType,
        string description,
        bool isRequired = false)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddDefinitionAsync(
            new AttributeDefinition
            {
                Code = AttributeCode.Create(name),
                AttributeType = attributeType,
                Description = AttributeDescription.Create(description),
                IsRequired = isRequired
            },
            ct);
    }

    /// <summary>
    /// Replaces the schema's <c>userName</c> attribute definition's data type, so a test can make it
    /// case-exact. <see cref="InitializeAsync"/> always registers <c>userName</c> non-case-exact and
    /// unique first; this replaces it in place, keeping uniqueness.
    /// </summary>
    public async Task MakeUserNameCaseExactAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var getResult = await UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        getResult.Found.ShouldBeTrue();
        var schema = getResult.Item!;
        var userName = schema.AttributeDefinitions.Single(d =>
            d.Code.Value.Equals("username", StringComparison.OrdinalIgnoreCase));
        schema.AttributeDefinitions.Remove(userName);
        schema.AttributeDefinitions.Add(userName with
        {
            AttributeType = new ScalarAttributeType(ScalarDataType.String, Casing: AttributeCasing.Sensitive)
        });
        var updateResult = await UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct);
        updateResult.IsSuccess.ShouldBeTrue();
    }

    /// <summary>
    /// Replaces the schema definition whose code matches <paramref name="definition"/> ignoring case,
    /// so a test can change only the spelling of an attribute or property name.
    /// </summary>
    public async Task ReplaceAttributeDefinitionAsync(AttributeDefinition definition)
    {
        var ct = TestContext.Current.CancellationToken;
        var getResult = await UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        getResult.Found.ShouldBeTrue();
        var schema = getResult.Item!;
        _ = schema.AttributeDefinitions.Remove(schema.AttributeDefinitions.Single(d => d.Code == definition.Code));
        schema.AttributeDefinitions.Add(definition);
        var updateResult = await UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct);
        updateResult.IsSuccess.ShouldBeTrue();
    }

    /// <summary>
    /// Stores a profile record directly, without the checks the profile APIs apply, so a test can
    /// start from data an earlier version could have stored.
    /// </summary>
    internal async Task<UserSubjectId> StoreProfileDirectlyAsync(params AttributeValueDso.V1[] attributes)
    {
        var ct = TestContext.Current.CancellationToken;
        var subjectId = UserSubjectId.New();
        var profile = new Duende.UserManagement.Profiles.Internal.UserProfile(
            subjectId, await UserProfileAdmin.GetSchemaAsync(ct), ValidatedAttributeValueCollection.Empty);
        var dso = new UserProfileDso.V1(profile.Id.Uuid.Value, subjectId.Value, attributes);
        var profileOperation = CreateOperation.For(profile.Id.Uuid, dso,
            [DataStorageKey.Create(ProfileSubjectKey.Create(subjectId))], new SearchFieldsBuilder().Build(), Expiration.NoExpiration);
        var userOperation = UserRepository.CreateBatchOperation(subjectId, [UserProfileRepository.GetAspectRef(profile, 1)]);
        var storage = await Services.GetRequiredService<IPartitionedStorageFactory>()
            .GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        (await storage.ExecuteBatchAsync([userOperation, profileOperation], [], ct)).Success.ShouldBeTrue();
        return subjectId;
    }

    /// <summary>
    /// Reads a profile's stored attributes directly, with names and values exactly as stored.
    /// </summary>
    internal async Task<IReadOnlyDictionary<string, JsonElement>> ReadStoredProfileAttributesAsync(UserSubjectId subjectId)
    {
        var ct = TestContext.Current.CancellationToken;
        var storage = await Services.GetRequiredService<IPartitionedStorageFactory>()
            .GetPartitionedStorageAsync(DataCategoryName.UserManagement, ct);
        var result = await storage.TryReadAsync(UserProfileDso.EntityType, DataStorageKey.Create(ProfileSubjectKey.Create(subjectId)), ct);
        result.Found.ShouldBeTrue();
        return UserProfileDso.ToCurrent(result.Dso).Attributes.ToDictionary(a => a.Name, a => JsonSerializer.SerializeToElement(a.Value));
    }

    private async Task AddDefinitionAsync(AttributeDefinition definition, Ct ct)
    {
        var getResult = await UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found ? getResult.Item! : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };
        schema.AttributeDefinitions.Add(definition);
        var saveResult = getResult.Found
            ? await UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await UserSchemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    /// <summary>
    /// Registers the default RFC 7643 User schema.
    /// Must be called after <see cref="InitializeAsync"/>.
    /// </summary>
    public async Task RegisterScimUserSchemaAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var getResult = await UserSchemaAdmin.GetAsync(SchemaId.UserProfile, ct);
        var schema = getResult.Found
            ? getResult.Item!
            : new SchemaConfiguration { SchemaId = SchemaId.UserProfile };

        foreach (var group in DefaultScimUserSchema.Groups)
        {
            var existing = schema.Groups.SingleOrDefault(candidate => candidate.Code == group.Code);
            if (existing is not null)
            {
                _ = schema.Groups.Remove(existing);
            }
            schema.Groups.Add(group);
        }

        foreach (var definition in DefaultScimUserSchema.AttributeDefinitions)
        {
            var existing = schema.AttributeDefinitions.SingleOrDefault(candidate => candidate.Code == definition.Code);
            if (existing is not null)
            {
                _ = schema.AttributeDefinitions.Remove(existing);
            }
            schema.AttributeDefinitions.Add(definition);
        }

        var saveResult = getResult.Found
            ? await UserSchemaAdmin.UpdateAsync(SchemaId.UserProfile, schema, getResult.Version!.Value, ct)
            : await UserSchemaAdmin.CreateAsync(schema, ct);
        saveResult.IsSuccess.ShouldBeTrue();
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null)
        {
            await _server.DisposeAsync();
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Post-configures <see cref="JwtBearerOptions"/> for the SCIM authentication scheme
    /// to use a symmetric signing key and disable OIDC discovery in tests.
    /// </summary>
    private sealed class TestJwtBearerPostConfigureOptions : IPostConfigureOptions<JwtBearerOptions>
    {
        public void PostConfigure(string? name, JwtBearerOptions options)
        {
            if (name == Duende.UserManagement.Scim.Internal.ScimConstants.AuthenticationScheme)
            {
                UseTestTokenValidation(options);
            }
        }
    }

    internal static void UseTestTokenValidation(JwtBearerOptions options)
    {
        // Disable metadata discovery — use manual configuration
        options.Configuration = new OpenIdConnectConfiguration();
        options.TokenValidationParameters.IssuerSigningKey = SigningKey;
        options.TokenValidationParameters.ValidIssuer = TestIssuer;
        options.TokenValidationParameters.ValidateAudience = true;
        options.TokenValidationParameters.ValidAudiences = [TestAudience];
        options.TokenValidationParameters.ValidateLifetime = true;
        options.TokenValidationParameters.ValidateIssuerSigningKey = true;

        // On the SCIM scheme, setting Authority reaches JwtBearerOptions in time for the framework's
        // own post-configure to build a remote ConfigurationManager from it. Callers apply this in a
        // post-configure registered after that, so it runs last, and overwrite it with a static manager
        // over the manual Configuration above, so no HTTP discovery fetch happens in these tests.
        options.ConfigurationManager =
            new StaticConfigurationManager<OpenIdConnectConfiguration>(options.Configuration);
    }
}
