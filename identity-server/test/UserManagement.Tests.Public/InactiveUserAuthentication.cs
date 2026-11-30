// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using Duende.IdentityServer.DataExtensions;
using Duende.Platform.UserManagement.Fixtures;
using Duende.UserManagement;
using Duende.UserManagement.Authentication;
using Duende.UserManagement.Authentication.External;
using Duende.UserManagement.Authentication.Internal.Storage;
using Duende.UserManagement.Authentication.Otp;
using Duende.UserManagement.Authentication.Passkeys;
using Duende.UserManagement.Authentication.Passwords;
using Duende.UserManagement.Authentication.RecoveryCodes;
using Duende.UserManagement.Authentication.Totp;
using Duende.UserManagement.Profiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.Platform.UserManagement;

[Trait("PasswordHashing", "True")]
public sealed class InactiveUserAuthentication : IAsyncLifetime
{
    private const string Origin = "https://example.com";

    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private ServiceProvider _sp = null!;

    public async ValueTask InitializeAsync() =>
        _sp = await UsersServiceProviderFactory.CreateUsersBuilderAsync(
            options =>
            {
                options.Passwords.MaxAgeDays = 1;
                // Keeps repeated attempts below the throttling limit.
                options.Throttling.MaxAttemptsPerWindow = 20;
            },
            addDataProtection: false,
            configureServices: services => services.AddFakeLogging());

    public ValueTask DisposeAsync() => _sp.DisposeAsync();

    private T Get<T>() where T : notnull => _sp.GetRequiredService<T>();

    [Theory]
    [InlineData("password")]
    [InlineData("expired_password")]
    [InlineData("otp")]
    [InlineData("totp")]
    [InlineData("recovery_code")]
    [InlineData("passkey")]
    [InlineData("external_login")]
    public async Task Inactive_user_is_refused_with_the_wrong_credential_result(string authenticator)
    {
        Func<Task> assertRefused;
        UserSubjectId subjectId;

        switch (authenticator)
        {
            case "password" or "expired_password":
            {
                subjectId = await Get<IExternalAuthenticator>().CreateUserAsync(TestData.CreateExternalAuthenticatorAddress(), _ct);
                await TestData.AddAttributeDefinitions(Get<ISchemaAdmin>(), _ct);
                var attributes = TestData.CreateAttributes(await Get<IUserProfileSelfService>().GetSchemaAsync(_ct));
                var attribute = attributes.ElementAt(0);
                _ = (await Get<IUserProfileSelfService>().TryCreateAsync(subjectId, attributes.Validate(), _ct)).ShouldNotBeNull();
                var (password, supplied) = await TestData.CreatePasswordPairAsync(Get<IUserAuthenticatorsSelfService>(), subjectId, _ct);
                (await Get<IUserAuthenticatorsSelfService>().TrySetPasswordAsync(subjectId, password, _ct)).ShouldBeTrue();
                if (authenticator == "expired_password")
                {
                    var expiryTime = Get<FakeTimeProvider>();
                    expiryTime.SetUtcNow(expiryTime.GetUtcNow().AddDays(2));
                }

                assertRefused = async () =>
                {
                    var wrongPassword = NonValidatedPassword.Create($"wrong-{Guid.NewGuid()}");
                    _ = (await Get<IPasswordAuthenticator>().TryAuthenticateAsync(attribute.Code, attribute.UntypedValue, wrongPassword, _ct))
                        .ShouldBeOfType<PasswordAuthenticationResult.Failure>();
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.Password())).ShouldBe(1);

                    // Refused, but verification still resets the failed-attempt count.
                    _ = (await Get<IPasswordAuthenticator>().TryAuthenticateAsync(attribute.Code, attribute.UntypedValue, supplied, _ct))
                        .ShouldBeOfType<PasswordAuthenticationResult.Failure>();
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.Password())).ShouldBe(0);
                };
                break;
            }
            case "otp":
            {
                var address = TestData.CreateOtpAddress();
                subjectId = (await SignInWithOtpAsync(address)).ShouldBeOfType<OtpAuthenticationResult.Success>().UserSubjectId;
                assertRefused = async () => _ = (await SignInWithOtpAsync(address)).ShouldBeOfType<OtpAuthenticationResult.Failure>();
                break;
            }
            case "totp":
            {
                var time = Get<FakeTimeProvider>();
                subjectId = await Get<IUserAuthenticatorsSelfService>().CreateUserWithTotpAuthenticator(
                    Get<IExternalAuthenticator>(), TestData.UnixTimeSeconds2000, PlainTextTotp.Create(TestData.Totp2000), time, _ct);

                assertRefused = async () =>
                {
                    var wrongTotp = PlainTextTotp.Create("000000");
                    (await Get<ITotpAuthenticator>().TryAuthenticateAsync(subjectId, TotpDeviceName.Default, wrongTotp, _ct)).ShouldBeFalse();
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.Totp(TotpDeviceName.Default))).ShouldBe(1);

                    // Refused, but verification still resets the failed-attempt count.
                    time.SetUtcNow(DateTimeOffset.FromUnixTimeSeconds((long)TestData.UnixTimeSeconds2005));
                    (await Get<ITotpAuthenticator>().TryAuthenticateAsync(subjectId, TotpDeviceName.Default, PlainTextTotp.Create(TestData.Totp2005), _ct)).ShouldBeFalse();
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.Totp(TotpDeviceName.Default))).ShouldBe(0);
                };
                break;
            }
            case "recovery_code":
            {
                subjectId = await Get<IExternalAuthenticator>().CreateUserAsync(TestData.CreateExternalAuthenticatorAddress(), _ct);
                var codes = (await Get<IUserAuthenticatorsSelfService>().TryCreateRecoveryCodesAsync(subjectId, _ct)).ShouldNotBeNull();

                assertRefused = async () =>
                {
                    // A wrong code first records an ordinary verified failure.
                    var wrongCode = PlainTextRecoveryCode.Create("ABCDE12345");
                    (await Get<IRecoveryCodeAuthenticator>().TryAuthenticateAsync(subjectId, wrongCode, _ct)).ShouldBeFalse();
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.RecoveryCode())).ShouldBe(1);

                    // Refused, but verification still uses up the recovery code and resets the failed-attempt count.
                    (await Get<IRecoveryCodeAuthenticator>().TryAuthenticateAsync(subjectId, codes.ElementAt(0), _ct)).ShouldBeFalse();
                    (await Get<IUserAuthenticatorsSelfService>().TryGetAsync(subjectId, _ct))!.RecoveryCodeCount.ShouldBe(codes.Count - 1);
                    (await GetFailedAttemptCountAsync(subjectId, new AuthenticatorKey.RecoveryCode())).ShouldBe(0);
                };
                break;
            }
            case "passkey":
            {
                subjectId = await Get<IExternalAuthenticator>().CreateUserAsync(TestData.CreateExternalAuthenticatorAddress(), _ct);
                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var credentialId = RandomNumberGenerator.GetBytes(32);
                _ = (await RegisterPasskeyAsync(Get<IPasskeyCeremonies>(), Get<IUserAuthenticatorsSelfService>(), subjectId, credentialId, key, Origin, _ct))
                    .ShouldNotBeNull();

                assertRefused = async () =>
                {
                    using (key)
                    {
                        var result = await AuthenticateWithPasskeyAsync(Get<IPasskeyCeremonies>(), credentialId, key, Origin, _ct);
                        _ = result.ShouldBeOfType<PasskeyAuthenticationCompleteResult.Failure>();
                    }

                    // Refused, but verification still advances the sign count.
                    var credentialKey = PasskeyCredentialId.Load(credentialId);
                    var storedRecord = await Get<UserAuthenticatorsRepository>().TryReadAsync(subjectId, _ct);
                    var storedCredential = storedRecord.ShouldNotBeNull().UserAuthenticators.TryGet(credentialKey);
                    storedCredential.ShouldNotBeNull().SignCount.ShouldBe(1u);
                };
                break;
            }
            case "external_login":
            {
                var address = TestData.CreateExternalAuthenticatorAddress();
                subjectId = await Get<IExternalAuthenticator>().CreateUserAsync(address, _ct);
                assertRefused = async () => _ = (await Get<IExternalAuthenticator>().TryAuthenticateAsync(address, _ct))
                    .ShouldBeOfType<ExternalAuthenticationResult.Failure>();
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(authenticator));
        }

        (await Get<IUserAdmin>().TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();
        Get<FakeLogCollector>().Clear();

        await assertRefused();

        Get<FakeLogCollector>().GetSnapshot().ShouldContain(record =>
            record.Level == LogLevel.Information
            && record.Message.Contains(subjectId.Value, StringComparison.Ordinal)
            && record.Message.Contains("because the user is inactive", StringComparison.Ordinal));
        Get<FakeLogCollector>().GetSnapshot().ShouldNotContain(record =>
            record.Message.Contains("authentication succeeded", StringComparison.OrdinalIgnoreCase)
            || record.Message.Contains("verification succeeded", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Reactivating_a_user_restores_sign_in()
    {
        var externalAuthenticator = Get<IExternalAuthenticator>();
        var selfService = Get<IUserAuthenticatorsSelfService>();
        var profileSelfService = Get<IUserProfileSelfService>();
        var passwordAuthenticator = Get<IPasswordAuthenticator>();
        var userAdmin = Get<IUserAdmin>();

        var subjectId = await externalAuthenticator.CreateUserAsync(TestData.CreateExternalAuthenticatorAddress(), _ct);
        await TestData.AddAttributeDefinitions(Get<ISchemaAdmin>(), _ct);
        var attributes = TestData.CreateAttributes(await profileSelfService.GetSchemaAsync(_ct));
        var attribute = attributes.ElementAt(0);
        _ = (await profileSelfService.TryCreateAsync(subjectId, attributes.Validate(), _ct)).ShouldNotBeNull();
        var (password, supplied) = await TestData.CreatePasswordPairAsync(selfService, subjectId, _ct);
        (await selfService.TrySetPasswordAsync(subjectId, password, _ct)).ShouldBeTrue();

        (await userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();
        _ = (await passwordAuthenticator.TryAuthenticateAsync(attribute.Code, attribute.UntypedValue, supplied, _ct))
            .ShouldBeOfType<PasswordAuthenticationResult.Failure>();

        (await userAdmin.TrySetIsActiveAsync(subjectId, true, _ct)).ShouldBeTrue();
        var reactivated = await passwordAuthenticator.TryAuthenticateAsync(attribute.Code, attribute.UntypedValue, supplied, _ct);
        reactivated.ShouldBeOfType<PasswordAuthenticationResult.Success>().UserSubjectId.ShouldBe(subjectId);
    }

    [Fact]
    public async Task Password_refuses_inactive_user_with_a_valid_password_but_still_rehashes()
    {
        var dbId = Guid.NewGuid();
        var externalAuthenticatorAddress = TestData.CreateExternalAuthenticatorAddress();
        var passwordText = $"ABcd12!@{Guid.NewGuid()}";

        UserSubjectId subjectId;
        AttributeCode attributeCode;
        object attributeValue;

        // The seed provider must stay open for the rest of the test: its in-memory sqlite database
        // is destroyed once its last connection closes.
        await using var seedProvider = await UsersServiceProviderFactory.CreateUsersBuilderAsync(
            configureOptions: options => options.Passwords.PreferredHashAlgorithm = LegacyPasswordHashAlgorithm.AlgorithmId,
            addDataProtection: true,
            configureServices: services => _ = services.AddSingleton<IPasswordHashAlgorithm, LegacyPasswordHashAlgorithm>(),
            dbId: dbId);
        {
            var selfService = seedProvider.GetRequiredService<IUserAuthenticatorsSelfService>();
            var profileSelfService = seedProvider.GetRequiredService<IUserProfileSelfService>();
            var schemaAdmin = seedProvider.GetRequiredService<ISchemaAdmin>();
            var userAdmin = seedProvider.GetRequiredService<IUserAdmin>();

            subjectId = await seedProvider.GetRequiredService<IExternalAuthenticator>().CreateUserAsync(externalAuthenticatorAddress, _ct);

            await TestData.AddAttributeDefinitions(schemaAdmin, _ct);
            var schema = await profileSelfService.GetSchemaAsync(_ct);
            var attributes = TestData.CreateAttributes(schema);
            var attribute = attributes.ElementAt(0);
            attributeCode = attribute.Code;
            attributeValue = attribute.UntypedValue;
            _ = (await profileSelfService.TryCreateAsync(subjectId, attributes.Validate(), _ct)).ShouldNotBeNull();

            var password = await selfService.ValidatePasswordAsync(subjectId, passwordText, _ct);
            (await selfService.TrySetPasswordAsync(subjectId, password, _ct)).ShouldBeTrue();

            (await userAdmin.TrySetIsActiveAsync(subjectId, false, _ct)).ShouldBeTrue();
        }

        await using var authProvider = await UsersServiceProviderFactory.CreateUsersBuilderAsync(
            configureOptions: null,
            addDataProtection: true,
            configureServices: services => _ = services.AddSingleton<IPasswordHashAlgorithm, LegacyPasswordHashAlgorithm>(),
            dbId: dbId);

        var auth = authProvider.GetRequiredService<IPasswordAuthenticator>();
        var authenticatorsRepo = authProvider.GetRequiredService<UserAuthenticatorsRepository>();

        // Refused, but verification still rehashes the password.
        var correctPassword = NonValidatedPassword.Create(passwordText);
        var result = await auth.TryAuthenticateAsync(attributeCode, attributeValue, correctPassword, _ct);
        _ = result.ShouldBeOfType<PasswordAuthenticationResult.Failure>();

        var stored = await authenticatorsRepo.TryReadAsync(subjectId, _ct);
        stored.ShouldNotBeNull().UserAuthenticators.HashedPassword.ShouldNotBeNull()
            .AlgorithmId.ShouldNotBe(LegacyPasswordHashAlgorithm.AlgorithmId);
    }

    private sealed class LegacyPasswordHashAlgorithm : IPasswordHashAlgorithm
    {
        public const string AlgorithmId = "legacy-test-algo";

        string IPasswordHashAlgorithm.AlgorithmId => AlgorithmId;

        public HashedPasswordData Hash(string password) =>
            new(AlgorithmId, System.Text.Encoding.UTF8.GetBytes(password), [], new Dictionary<string, string>());

        public bool Verify(string password, HashedPasswordData data) =>
            System.Text.Encoding.UTF8.GetBytes(password).SequenceEqual([.. data.Hash]);

        public bool NeedsRehash(HashedPasswordData data) => data.AlgorithmId != AlgorithmId;
    }

    private async Task<int> GetFailedAttemptCountAsync(UserSubjectId subjectId, AuthenticatorKey key)
    {
        var record = await Get<UserAuthenticatorsRepository>().TryReadAsync(subjectId, _ct);
        return record?.UserAuthenticators.GetFailureState(key).FailedAttemptCount ?? 0;
    }

    private async Task<OtpAuthenticationResult> SignInWithOtpAsync(OtpAddress address)
    {
        var sent = (await Get<IOtpSender>().TrySendOtpAsync(address, _ct)).ShouldBeOfType<SendOtpResult.Sent>();
        var otp = Get<FakeOtpDispatcher>().Calls.Last().Otp;
        var time = Get<FakeTimeProvider>();
        time.SetUtcNow(time.GetUtcNow() + sent.SendingBlockedFor);
        return await Get<IOtpAuthenticator>().TryAuthenticateAsync(otp, sent.Token, _ct);
    }

    private static async Task<PasskeyCredentialData?> RegisterPasskeyAsync(
        IPasskeyCeremonies ceremonies,
        IUserAuthenticatorsSelfService selfService,
        UserSubjectId subjectId,
        byte[] credentialId,
        ECDsa authenticatorKey,
        string origin,
        Ct ct)
    {
        var session = await ceremonies.BeginRegistrationAsync(subjectId, "user@example.com", "Example User", ct);

        var clientData = WebAuthnFixtures.CreateClientDataJson(
            PasskeyConstants.ClientDataType.Create, session.Options.Challenge, origin);
        var attestationObject = WebAuthnFixtures.CreateAttestationObjectWithEcdsa(
            PasskeyConstants.AttestationFormat.None, new Uri(origin).Host, credentialId, authenticatorKey, flags: 0x45);
        var request = WebAuthnFixtures.CreateCompleteRegistrationRequest(
            session.ChallengeId, clientData, attestationObject, credentialId, "My Passkey");

        var result = await ceremonies.CompleteRegistrationAsync(request, ct);
        if (result is not PasskeyRegistrationCompleteResult.Success success)
        {
            return null;
        }

        var saved = await selfService.TryAddPasskeyAsync(subjectId, success.Credential, ct);
        return saved ? success.Credential : null;
    }

    private static async Task<PasskeyAuthenticationCompleteResult> AuthenticateWithPasskeyAsync(
        IPasskeyCeremonies ceremonies,
        byte[] credentialId,
        ECDsa authenticatorKey,
        string origin,
        Ct ct)
    {
        var beginResult = await ceremonies.BeginAuthenticationAsync(ct);
        var session = ((PasskeyAuthenticationBeginResult.Success)beginResult).Session;

        var clientData = WebAuthnFixtures.CreateClientDataJson(
            PasskeyConstants.ClientDataType.Get, session.Options.Challenge, origin);
        var authenticatorData = WebAuthnFixtures.CreateAuthenticatorData(new Uri(origin).Host, flags: 0x01, signCount: 1);
        var clientDataBytes = WebAuthnFixtures.DecodeBase64Url(clientData);
        var signature = WebAuthnFixtures.CreateValidSignature(authenticatorKey, authenticatorData, clientDataBytes);
        var request = new PasskeyCompleteAuthenticationRequest
        {
            ChallengeId = session.ChallengeId,
            Id = Base64Url.EncodeToString(credentialId),
            RawId = Base64Url.EncodeToString(credentialId),
            Type = PasskeyConstants.CredentialType.PublicKey,
            Response = new AuthenticatorAssertionResponse
            {
                ClientDataJSON = clientData,
                AuthenticatorData = Base64Url.EncodeToString(authenticatorData),
                Signature = signature
            }
        };

        return await ceremonies.CompleteAuthenticationAsync(request, ct);
    }
}
