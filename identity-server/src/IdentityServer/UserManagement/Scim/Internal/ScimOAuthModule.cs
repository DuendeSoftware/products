// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Scim.Internal;

/// <summary>
/// Registers JWT bearer authentication for the SCIM scheme.
/// </summary>
internal sealed class ScimOAuthModule
{
    public static void Register(IServiceCollection services)
    {
        _ = services.AddAuthentication()
            .AddJwtBearer(ScimConstants.AuthenticationScheme, _ => { });

        // Registered as IConfigureOptions<JwtBearerOptions> (not IPostConfigureOptions<>), and after
        // AddJwtBearer(...), so it runs before ASP.NET Core's own JwtBearerPostConfigureOptions
        // (registered by AddJwtBearer itself). That framework post-configure builds the discovery
        // ConfigurationManager only when Authority or MetadataAddress is already set, so Authority
        // must land here, in a Configure step, not in a PostConfigure step.
        _ = services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ScimJwtBearerConfigureOptions>();

        // Security flags stay in a PostConfigure step, which runs after any host Configure<JwtBearerOptions>
        // call, so a host can't accidentally switch them off.
        _ = services.AddSingleton<IPostConfigureOptions<JwtBearerOptions>, ScimJwtBearerPostConfigureOptions>();
    }

    private sealed class ScimJwtBearerConfigureOptions(IOptions<ScimOAuthOptions> scimOptions)
        : IConfigureNamedOptions<JwtBearerOptions>
    {
        public void Configure(string? name, JwtBearerOptions options)
        {
            if (name != ScimConstants.AuthenticationScheme)
            {
                return;
            }

            var scimAuth = scimOptions.Value;

            // Never set an empty string: that would make the framework's post-configure build a
            // ConfigurationManager with no authority to resolve.
            if (!string.IsNullOrWhiteSpace(scimAuth.Authority))
            {
                options.Authority = scimAuth.Authority;
            }

            options.RequireHttpsMetadata = scimAuth.RequireHttpsMetadata;
            options.TokenValidationParameters.ValidAudiences = [scimAuth.Audience];
        }

        public void Configure(JwtBearerOptions options)
        {
            // Unnamed Configure is a no-op: this configure step only applies to the SCIM scheme.
        }
    }

    private sealed class ScimJwtBearerPostConfigureOptions(IServiceProvider serviceProvider)
        : IPostConfigureOptions<JwtBearerOptions>
    {
        public void PostConfigure(string? name, JwtBearerOptions options)
        {
            if (name != ScimConstants.AuthenticationScheme)
            {
                return;
            }

            options.MapInboundClaims = false;
            options.TokenValidationParameters.ValidateIssuer = true;
            options.TokenValidationParameters.ValidateAudience = true;
            options.TokenValidationParameters.ValidateLifetime = true;
            options.TokenValidationParameters.RequireExpirationTime = true;

            // Marks identities from a token this scheme validated, so a rejected SCIM request can tell
            // them apart from a sign-in by another scheme (including one ForwardAuthenticate points to)
            options.TokenValidationParameters.AuthenticationType = ScimConstants.AuthenticationScheme;

            // When SCIM validates in-process (ConfigurationManager is the local-issuer manager,
            // set by ScimLocalIssuerJwtBearerConfigureOptions, another Configure step that already ran)
            // an id_token from the same space can also match the issuer and signing keys. Its audience
            // is its client id, so it only carries the configured SCIM audience if those values match.
            // A distinct access-token type rules it out. With an explicit Authority (an external IdP),
            // leave ValidTypes alone: that IdP's token-type conventions are none of SCIM's business.
            if (options.ConfigurationManager is not ScimLocalIssuerConfigurationManager)
            {
                return;
            }

            // IdentityServerOptions may be unavailable when SCIM's module is exercised without
            // IdentityServer (for example in options-only tests): skip the type check rather than throw.
            var identityServerOptions = (serviceProvider.GetService(typeof(IOptions<IdentityServerOptions>))
                as IOptions<IdentityServerOptions>)?.Value;
            if (identityServerOptions is null)
            {
                return;
            }

            // A blank AccessTokenJwtType leaves "typ" out of the extra headers, so the JWT handler
            // emits "JWT", the same type as id_tokens. "JWT" set explicitly still enables the type
            // check, but gives no protection against id_tokens.
            if (identityServerOptions.AccessTokenJwtType.IsPresent())
            {
                options.TokenValidationParameters.ValidTypes = [identityServerOptions.AccessTokenJwtType];
            }
        }
    }
}

