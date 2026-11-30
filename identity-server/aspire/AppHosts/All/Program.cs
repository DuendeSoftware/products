// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using AppHosts.All;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// Create a collection of the project resources to be used by the orchestrator
// This will allow us to refer back to the projects when setting up references.
var projectRegistry = new Dictionary<string, IResourceBuilder<DotnetProjectResource>>();

// Configure options
var appConfig = builder.Configuration
    .GetSection("AspireProjectConfiguration")
    .Get<AppHostConfiguration>();
if (appConfig is null)
{
    throw new InvalidOperationException("AspireProjectConfiguration not found in appsettings.json");
}

ConfigureIdentityServerHosts();
ConfigureApis();
ConfigureClients();

builder.Build().Run();

void ConfigureIdentityServerHosts()
{
    // These hosts don't require additional infrastructure
    if (HostIsEnabled("Host_Main10"))
    {
        var hostMain = builder
            .AddDotnetProject("is-host", "../../../hosts/Main10/Host.Main10.csproj")
            .WithHttpHealthCheck(path: "/.well-known/openid-configuration");

        projectRegistry.Add("is-host", hostMain);
    }


    // These hosts require a database
    var dbHosts = new List<string>
    {
        "Host_AspNetIdentity10",
        "Host_EntityFramework10"
    };

    if (dbHosts.Any(HostIsEnabled))
    {
        // Adds SQL Server to the builder (requires Docker).
        // Feel free to use your preferred docker management service.
        var sqlServer = builder
            .AddSqlServer(name: "SqlServer", port: 62949)
            .WithLifetime(ContainerLifetime.Persistent);

        var identityServerDb = sqlServer
            .AddDatabase(name: "IdentityServerDb", databaseName: "IdentityServer");

        if (HostIsEnabled("Host_AspNetIdentity10"))
        {
            var hostAspNetIdentity = builder.AddDotnetProject("is-host", "../../../hosts/AspNetIdentity10/Host.AspNetIdentity10.csproj")
                .WithHttpHealthCheck(path: "/.well-known/openid-configuration")
                .WithReference(identityServerDb, connectionName: "DefaultConnection");

            if (appConfig.RunDatabaseMigrations)
            {
                var aspnetMigration = builder.AddDotnetProject("aspnetidentitydb-migrations", "../../../migrations/AspNetIdentityDb/AspNetIdentityDb.csproj")
                    .WithReference(identityServerDb, connectionName: "DefaultConnection")
                    .WaitFor(identityServerDb);
                _ = hostAspNetIdentity.WaitForCompletion(aspnetMigration);
            }

            projectRegistry.Add("is-host", hostAspNetIdentity);
        }

        if (HostIsEnabled("Host_EntityFramework10"))
        {
            var hostEntityFramework = builder.AddDotnetProject("is-host", "../../../hosts/EntityFramework10/Host.EntityFramework10.csproj")
                .WithHttpHealthCheck(path: "/.well-known/openid-configuration")
                .WithReference(identityServerDb, connectionName: "DefaultConnection");

            if (appConfig.RunDatabaseMigrations)
            {
                var idSrvMigration = builder.AddDotnetProject("identityserverdb-migrations", "../../../migrations/IdentityServerDb/IdentityServerDb.csproj")
                    .WithReference(identityServerDb, connectionName: "DefaultConnection")
                    .WaitFor(identityServerDb);
                _ = hostEntityFramework.WaitForCompletion(idSrvMigration);
            }

            projectRegistry.Add("is-host", hostEntityFramework);
        }
    }

    bool HostIsEnabled(string name) =>
        appConfig.IdentityHost?.Equals(name, StringComparison.OrdinalIgnoreCase) ?? false;
}

void ConfigureApis()
{
    RegisterApiIfEnabled("ResourceBasedApi", "resource-based-api", "../../../clients/src/APIs/ResourceBasedApi/ResourceBasedApi.csproj");
    RegisterApiIfEnabled("MtlsApi", "mtls-api", "../../../clients/src/APIs/MtlsApi/MtlsApi.csproj");
}

void ConfigureClients()
{
    ConfigureWebClients();
    ConfigureConsoleClients();
}

void ConfigureWebClients()
{
    _ = RegisterClientIfEnabled("JsOidc", "js-oidc", "../../../clients/src/JsOidc/JsOidc.csproj");
    _ = RegisterTemplateIfEnabled("IdentityServerTemplate", "template-is", "../../../templates/src/IdentityServer/IdentityServerTemplate.csproj", 7001);
    _ = RegisterTemplateIfEnabled("IdentityServerEmpty", "template-is-empty", "../../../templates/src/IdentityServerEmpty/IdentityServerEmpty.csproj", 7002);
    _ = RegisterTemplateIfEnabled("IdentityServerInMem", "template-is-inmem", "../../../templates/src/IdentityServerInMem/IdentityServerInMem.csproj", 7003);
    _ = RegisterTemplateIfEnabled("IdentityServerAspNetIdentity", "template-is-aspid", "../../../templates/src/IdentityServerAspNetIdentity/IdentityServerAspNetIdentity.csproj", 7004);
    _ = RegisterTemplateIfEnabled("IdentityServerEntityFramework", "template-is-ef", "../../../templates/src/IdentityServerEntityFramework/IdentityServerEntityFramework.csproj", 7005);
}

void ConfigureConsoleClients()
{
    _ = RegisterClientIfEnabled("ConsoleDcrClient", "console-dcr-client", "../../../clients/src/ConsoleDcrClient/ConsoleDcrClient.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("ConsoleEphemeralMtlsClient", "console-ephemeral-mtls-client", "../../../clients/src/ConsoleEphemeralMtlsClient/ConsoleEphemeralMtlsClient.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("ConsoleMTLSClient", "console-mtls-client", "../../../clients/src/ConsoleMTLSClient/ConsoleMTLSClient.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("WindowsConsoleSystemBrowser", "console-system-browser", "../../../clients/src/WindowsConsoleSystemBrowser/WindowsConsoleSystemBrowser.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("ConsoleScopesResources", "console-scopes-resources", "../../../clients/src/ConsoleScopesResources/ConsoleScopesResources.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("ConsoleCode", "console-code", "../../../clients/src/ConsoleCode/ConsoleCode.csproj", explicitStart: true);
    _ = RegisterClientIfEnabled("ConsoleResourceIndicators", "console-resource-indicators", "../../../clients/src/ConsoleResourceIndicators/ConsoleResourceIndicators.csproj", explicitStart: true);
}

bool ClientIsEnabled(string name)
{
    if (appConfig.UseClients == null)
    {
        return false;
    }

    return appConfig.UseClients.TryGetValue(name, out var enabled) && enabled;
}

void RegisterApiIfEnabled(string projectName, string name, string projectPath)
{
    if (ApiIsEnabled(projectName))
    {
        var api = builder.AddDotnetProject(name, projectPath)
            .WithEnvironment(
                name: "is-host",
                endpointReference: projectRegistry["is-host"].GetEndpoint(name: "https")
            );
        projectRegistry.Add(name, api);
    }
}

bool ApiIsEnabled(string projectName)
{
    if (appConfig.UseApis == null)
    {
        return false;
    }

    return appConfig.UseApis.TryGetValue(projectName, out var enabled) && enabled;
}

IResourceBuilder<DotnetProjectResource>? RegisterTemplateIfEnabled(string projectName, string name, string projectPath, int port) =>
    RegisterClientIfEnabled(projectName, name, projectPath, useLaunchProfile: false)?
        .WithHttpsEndpoint(port: port)
        .WithHttpHealthCheck(path: "/.well-known/openid-configuration");

IResourceBuilder<DotnetProjectResource>? RegisterClientIfEnabled(string projectName, string name, string projectPath, bool explicitStart = false, bool useLaunchProfile = true)
{
    if (ClientIsEnabled(projectName))
    {
        var resourceBuilder = useLaunchProfile ?
            builder.AddDotnetProject(name, projectPath) :
            builder.AddDotnetProject(name, projectPath, options => options.ExcludeLaunchProfile = true);
        _ = resourceBuilder.AddIdentityAndApiReferences(projectRegistry);
        if (explicitStart)
        {
            _ = resourceBuilder.WithExplicitStart();
        }

        return resourceBuilder;
    }

    return null;
}
