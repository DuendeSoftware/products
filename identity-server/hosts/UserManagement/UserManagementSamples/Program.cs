// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.CommandLine;

var programName = typeof(Program).Assembly.GetName().Name!.Replace(".", "-", StringComparison.Ordinal);

Option<Profile> profileOption = new("-p", "--profile") { DefaultValueFactory = _ => Profile.All };
var cmd = new RootCommand { profileOption };

cmd.SetAction(async cmdLine =>
{
    var builder = DistributedApplication.CreateBuilder(args);

    var mailpit = builder.AddContainer("mailpit", "axllent/mailpit")
        .WithContainerName($"{programName}-mailpit")
        .WithEndpoint(1026, 1025, "smtp", name: "mailpit-smtp", isProxied: false)
        .WithEndpoint(8026, 8025, "http", name: "mailpit-http", isProxied: false);

    var smtpEndpoint = mailpit.GetEndpoint("mailpit-smtp");

    var db = builder
        .AddPostgres($"postgres")
        .WithContainerName($"{programName}-postgres")
        .WithDataVolume($"{programName}-postgres-data")
        .WithLifetime(ContainerLifetime.Persistent)
        .WithPgAdmin(configureContainer => configureContainer
            .WithContainerName($"{programName}-pgadmin")
            .WithLifetime(ContainerLifetime.Persistent))
        .AddDatabase("postgres-db");

    var profile = cmdLine.GetValue(profileOption);

    if (profile is Profile.All or Profile.AuthenticationFlowWithWebComponent)
    {
        _ = builder.AddDotnetProject("authentication-component-flow", "../WebComponent/AuthenticationFlowWithWebComponent/AuthenticationFlowWithWebComponent.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.ExternalAuthentication)
    {
        _ = builder.AddDotnetProject("external-authentication", "../ExternalAuthentication/ExternalAuthentication.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.MfaStepUp)
    {
        _ = builder.AddDotnetProject("mfa-step-up", "../MfaStepUp/MfaStepUp.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.OtpAuthentication)
    {
        _ = builder.AddDotnetProject("otp-authentication", "../OtpAuthentication/OtpAuthentication.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.OtpIdentityServer)
    {
        var otpIdentityServer = builder.AddDotnetProject("otp-identity-server", "../OtpIdentityServer/OtpIdentityServer.csproj",
                options => options.LaunchProfileName = "https")
            .WithReference(db, "pgsql")
            .WithEndpoint("https", endpoint => endpoint.IsProxied = false)
            .WaitFor(db);

        _ = builder.AddDotnetProject("simple-web-app", "../SimpleWebApp/SimpleWebApp.csproj",
                options => options.LaunchProfileName = "https")
            .WithEndpoint("https", endpoint => endpoint.IsProxied = false)
            .WaitFor(otpIdentityServer);
    }

    if (profile is Profile.All or Profile.PasswordValidation)
    {
        _ = builder.AddDotnetProject("password-validation", "../PasswordValidation/PasswordValidation.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.PasskeyAuthentication)
    {
        _ = builder.AddDotnetProject("passkey-authentication", "../PasskeyAuthentication/PasskeyAuthentication.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.PasskeyAuthenticationAs2FA)
    {
        _ = builder.AddDotnetProject("passkey-authentication-as-2fa", "../PasskeyAuthenticationAs2FA/PasskeyAuthenticationAs2FA.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.PasskeyAuthenticationSdk)
    {
        _ = builder.AddDotnetProject("passkey-authentication-sdk", "../PasskeyAuthentication.Sdk/PasskeyAuthentication.Sdk.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.TotpAuthentication)
    {
        _ = builder.AddDotnetProject("totp-authentication", "../TotpAuthentication/TotpAuthentication.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.UserSearch)
    {
        _ = builder.AddDotnetProject("user-search", "../UserSearch/UserSearch.csproj")
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    if (profile is Profile.All or Profile.UserManagement)
    {
        _ = builder.AddDotnetProject("platform-user-management-app", "../PlatformUserManagementApp/PlatformUserManagementApp.csproj")
            .WithSmtp(smtpEndpoint)
            .WithReference(db, "pgsql")
            .WaitFor(db);

        _ = builder.AddDotnetProject("aspnet-identity-app", "../AspNetIdentityApp/AspNetIdentityApp.csproj")
            .WithSmtp(smtpEndpoint)
            .WithReference(db, "pgsql")
            .WaitFor(db);
    }

    await builder.Build().RunAsync();
});

return await cmd.Parse(args).InvokeAsync();

internal enum Profile
{
    All,
    AuthenticationFlowWithWebComponent,
    ExternalAuthentication,
    MfaStepUp,
    OtpAuthentication,
    OtpIdentityServer,
    PasskeyAuthentication,
    PasskeyAuthenticationAs2FA,
    PasskeyAuthenticationSdk,
    PasswordValidation,
    TotpAuthentication,
    UserManagement,
    UserSearch
}

internal static class AspireExtensions
{
    /// <summary>
    /// Injects SMTP configuration (Smtp:Host, Smtp:Port, Smtp:EnableSsl) from a mailpit endpoint.
    /// </summary>
    internal static IResourceBuilder<T> WithSmtp<T>(this IResourceBuilder<T> project, EndpointReference smtpEndpoint)
        where T : IResourceWithEnvironment =>
        project
            .WithEnvironment("Smtp__Host", smtpEndpoint.Property(EndpointProperty.Host))
            .WithEnvironment("Smtp__Port", smtpEndpoint.Property(EndpointProperty.Port))
            .WithEnvironment("Smtp__EnableSsl", "false");
}
