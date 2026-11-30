// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using UnitTests.Common;
using UnitTests.Validation.Setup;

namespace UnitTests.Validation.Secrets;

public class SecretValidationContextTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;

    private sealed class SpySecretsListValidator : ISecretsListValidator
    {
        public SecretValidationContext LastContext { get; private set; }

        public Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, Ct ct) =>
            throw new InvalidOperationException("Expected the context overload to be called.");

        public Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, SecretValidationContext context, Ct ct)
        {
            LastContext = context;
            return Task.FromResult(new SecretValidationResult { Success = true });
        }
    }

    private sealed class OldOverloadOnlySecretValidator : ISecretValidator
    {
        public bool WasCalled { get; private set; }

        public Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, Ct ct)
        {
            WasCalled = true;
            return Task.FromResult(new SecretValidationResult { Success = true });
        }
    }

    [Fact]
    public async Task Client_secret_validator_passes_client_in_context()
    {
        var spy = new SpySecretsListValidator();
        var clients = new InMemoryClientStore(TestClients.Get());
        var validator = new ClientSecretValidator(
            clients,
            CreateParser(),
            spy,
            new TestEventService(),
            new Logger<ClientSecretValidator>(new LoggerFactory()));

        var context = new DefaultHttpContext();
        var body = "client_id=roclient&client_secret=secret";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        context.Request.ContentType = "application/x-www-form-urlencoded";

        var result = await validator.ValidateAsync(context, _ct);

        result.IsError.ShouldBeFalse();
        spy.LastContext.ShouldNotBeNull();
        spy.LastContext.Client.ShouldNotBeNull();
        spy.LastContext.Client.ClientId.ShouldBe("roclient");
    }

    [Fact]
    public async Task Api_secret_validator_passes_context_without_client()
    {
        var spy = new SpySecretsListValidator();
        var resources = new InMemoryResourcesStore(TestScopes.GetIdentity(), TestScopes.GetApis(), TestScopes.GetScopes());
        var validator = new ApiSecretValidator(
            resources,
            CreateParser(),
            spy,
            new TestEventService(),
            new Logger<ApiSecretValidator>(new LoggerFactory()));

        var context = new DefaultHttpContext();
        var body = "client_id=api&client_secret=secret";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        context.Request.ContentType = "application/x-www-form-urlencoded";

        var result = await validator.ValidateAsync(context, _ct);

        result.IsError.ShouldBeFalse();
        spy.LastContext.ShouldNotBeNull();
        spy.LastContext.Client.ShouldBeNull();
    }

    [Fact]
    public async Task Secret_validator_passes_context_to_each_validator()
    {
        var spy = new SpySecretsListValidator();
        // SecretValidator only forwards to ISecretValidator instances, not ISecretsListValidator, so wrap the spy.
        var wrapped = new WrappingSecretValidator(spy);
        var validator = new SecretValidator(new FakeTimeProvider(DateTimeOffset.UtcNow), [wrapped], new Logger<SecretValidator>(new LoggerFactory()));

        var client = new Client { ClientId = "test" };
        var context = new SecretValidationContext { Client = client };
        var secret = new ParsedSecret { Id = "test", Credential = "secret", Type = IdentityServerConstants.ParsedSecretTypes.SharedSecret };

        var result = await ((ISecretsListValidator)validator).ValidateAsync([], secret, context, _ct);

        result.Success.ShouldBeTrue();
        spy.LastContext.ShouldBe(context);
    }

    private sealed class WrappingSecretValidator(SpySecretsListValidator inner) : ISecretValidator
    {
        public Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, Ct ct) =>
            inner.ValidateAsync(secrets, parsedSecret, ct);

        public Task<SecretValidationResult> ValidateAsync(IEnumerable<Secret> secrets, ParsedSecret parsedSecret, SecretValidationContext context, Ct ct) =>
            inner.ValidateAsync(secrets, parsedSecret, context, ct);
    }

    [Fact]
    public async Task Secret_validator_without_context_overload_is_still_called()
    {
        var oldOnly = new OldOverloadOnlySecretValidator();
        var validator = new SecretValidator(new FakeTimeProvider(DateTimeOffset.UtcNow), [oldOnly], new Logger<SecretValidator>(new LoggerFactory()));

        var secret = new ParsedSecret { Id = "test", Credential = "secret", Type = IdentityServerConstants.ParsedSecretTypes.SharedSecret };
        var context = new SecretValidationContext { Client = new Client { ClientId = "test" } };

        var result = await validator.ValidateAsync([], secret, context, _ct);

        result.Success.ShouldBeTrue();
        oldOnly.WasCalled.ShouldBeTrue();
    }

    private static ISecretsListParser CreateParser()
    {
        var options = TestIdentityServerOptions.Create();
        var parsers = new List<ISecretParser>
        {
            new BasicAuthenticationSecretParser(options, TestLogger.Create<BasicAuthenticationSecretParser>()),
            new PostBodySecretParser(options, TestLogger.Create<PostBodySecretParser>())
        };

        return new SecretParser(parsers, TestLogger.Create<SecretParser>());
    }
}
