// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

#nullable enable

using Duende.IdentityServer.DataExtensions;
using Duende.Storage.Internal.Operations;
using Duende.UserManagement.Authentication.Internal;
using Duende.UserManagement.Authentication.Internal.Storage;
using Duende.UserManagement.Internal;
using Duende.UserManagement.Internal.Licensing;
using Duende.UserManagement.Profiles.Internal.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Duende.UserManagement.Authentication.Passwords.Internal;

#pragma warning disable CA1812 // Avoid uninstantiated internal classes
internal sealed class PasswordAuthenticator(
    UserAuthenticatorsRepository authenticatorsRepo,
    UserProfileRepository profileRepo,
    ActiveUserGuard activeUserGuard,
    IAuthenticationAttemptPolicy attemptPolicy,
    ILogger<PasswordAuthenticator> logger,
    IOptions<UserAuthenticationOptions> options,
    TimeProvider timeProvider,
    PasswordHashAlgorithms algorithms,
    UserManagementLicenseValidator licenseValidator) : IPasswordAuthenticator
{
    public async Task<PasswordAuthenticationResult> TryAuthenticateAsync(
        AttributeCode code, object value, NonValidatedPassword password, Ct ct)
    {
        if (!licenseValidator.ValidatePassword())
        {
            UserManagementLicenseValidator.ThrowInvalidLicenseException("Your license does not include the Password feature.");
        }
        using var attributeScope = logger.BeginAttributeScope(code, value);
        logger.PasswordAuthenticationStarted(LogLevel.Debug, code, value);

        var profileRecord = await profileRepo.TryReadAsync(code, value, ct);
        var authenticatorsRecord = profileRecord is null ? null : await authenticatorsRepo.TryReadAsync(profileRecord.Value.UserProfile.SubjectId, ct);
        var key = new AuthenticatorKey.Password();

        if (profileRecord is null)
        {
            logger.PasswordAuthenticationUserProfileNotFound(LogLevel.Information, code, value);
        }
        else if (authenticatorsRecord is null)
        {
            logger.PasswordAuthenticationUserAuthenticatorsNotFound(LogLevel.Information, code, value);
        }
        else
        {
            var attemptInfo = authenticatorsRecord.Value.UserAuthenticators.GetFailureState(key);
            var context = new AuthenticationAttemptContext(
                authenticatorsRecord.Value.UserAuthenticators.SubjectId,
                new AuthenticatorAttemptInfo(key, attemptInfo.FailedAttemptCount, attemptInfo.LastFailedAtUtc, attemptInfo.RecentAttemptTimestamps.AsReadOnly(), attemptInfo.LockoutCount));

            if (await attemptPolicy.EvaluateAsync(context, ct) is AuthenticationAttemptDecision.Reject)
            {
                logger.PasswordAuthenticationThrottled(LogLevel.Warning, code, value);
                _ = Authentication.Internal.UserAuthenticators.TryAuthenticate(null, password, algorithms.Preferred, algorithms.All);
                return PasswordAuthenticationResult.Failure.Instance;
            }
        }

        var result = Authentication.Internal.UserAuthenticators.TryAuthenticate(authenticatorsRecord?.UserAuthenticators, password, algorithms.Preferred, algorithms.All);

        if (authenticatorsRecord is not null)
        {
            using var subjectIdScope = logger.BeginSubjectScope(authenticatorsRecord.Value.UserAuthenticators.SubjectId);
            var now = timeProvider.GetUtcNow();
            authenticatorsRecord.Value.UserAuthenticators.RecordAttempt(key, now, options.Value.Throttling.EffectiveVelocityRetentionWindow);

            if (result.Authenticated)
            {
                authenticatorsRecord.Value.UserAuthenticators.ResetFailedAttempts(key);

                if (result.NeedsRehash)
                {
                    var previousAlgorithmId = authenticatorsRecord.Value.UserAuthenticators.HashedPassword?.AlgorithmId;
                    authenticatorsRecord.Value.UserAuthenticators.RehashPassword(password.Value, algorithms.Preferred);
                    logger.PasswordRehashed(LogLevel.Information, previousAlgorithmId, algorithms.Preferred.AlgorithmId);
                }
            }
            else
            {
                logger.PasswordAuthenticationFailed(LogLevel.Information, code, value);
                authenticatorsRecord.Value.UserAuthenticators.RecordFailedAttempt(
                    key,
                    now,
                    options.Value.Throttling.FailureWindow,
                    options.Value.Throttling.MaxFailedAttempts);
            }
        }

        if (authenticatorsRecord is not null && await authenticatorsRepo.UpdateAsync(authenticatorsRecord.Value.UserAuthenticators, authenticatorsRecord.Value.Version, ct) is not UpdateResult.Success)
        {
            if (!result.Authenticated)
            {
                logger.OptimisticConcurrencyRetry(LogLevel.Warning);

                await AuthenticationFailureRecorder.RetryFailedAttemptAsync(
                    authenticatorsRecord.Value.UserAuthenticators.SubjectId,
                    key,
                    authenticatorsRepo,
                    logger,
                    timeProvider,
                    options.Value.Throttling.FailureWindow,
                    options.Value.Throttling.EffectiveVelocityRetentionWindow,
                    options.Value.Throttling.MaxFailedAttempts,
                    ct);
            }

            return PasswordAuthenticationResult.Failure.Instance;
        }

        if (!result.Authenticated || authenticatorsRecord is null)
        {
            return PasswordAuthenticationResult.Failure.Instance;
        }

        // Refuse inactive users after verification, and before the expiration check so that an
        // inactive user is never returned as Expired (which carries the subject ID).
        if (!await activeUserGuard.IsAllowedAsync(authenticatorsRecord.Value.UserAuthenticators.SubjectId, logger, ct))
        {
            return PasswordAuthenticationResult.Failure.Instance;
        }

        logger.PasswordAuthenticationSucceeded(LogLevel.Information, code, value);

        return CheckExpiration(authenticatorsRecord.Value.UserAuthenticators, options.Value.Passwords.MaxAgeDays, timeProvider.GetUtcNow());
    }

    private PasswordAuthenticationResult CheckExpiration(
        Authentication.Internal.UserAuthenticators authenticators,
        int? maxAgeDays,
        DateTimeOffset now)
    {
        var subjectId = authenticators.SubjectId;

        if (maxAgeDays is null or <= 0)
        {
            return new PasswordAuthenticationResult.Success(subjectId);
        }

        var clampedMaxAge = Math.Min(maxAgeDays.Value, 36500);
        var passwordSetAt = authenticators.PasswordSetAtUtc;
        if (passwordSetAt is null)
        {
            PasswordAuthLogMessages.PasswordExpiredUnknownAge(logger, subjectId.Value);
            return new PasswordAuthenticationResult.Expired(subjectId);
        }

        if (now >= passwordSetAt.Value.AddDays(clampedMaxAge))
        {
            var days = (int)(now - passwordSetAt.Value).TotalDays;
            PasswordAuthLogMessages.PasswordExpired(logger, subjectId.Value, days);
            return new PasswordAuthenticationResult.Expired(subjectId);
        }

        return new PasswordAuthenticationResult.Success(subjectId);
    }
}

internal static partial class PasswordAuthLogMessages
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Authentication attempt update hit an optimistic concurrency conflict for password authentication; retrying once to record the failed attempt.")]
    internal static partial void OptimisticConcurrencyRetry(ILogger logger);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Password re-hashed from algorithm '{PreviousAlgorithmId}' to preferred algorithm '{NewAlgorithmId}'.")]
    internal static partial void PasswordRehashed(ILogger logger, string? previousAlgorithmId, string newAlgorithmId);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "Password for user '{SubjectId}' has expired after {Days} days.")]
    internal static partial void PasswordExpired(ILogger logger, string subjectId, int days);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "Password for user '{SubjectId}' treated as expired because the password creation date is unknown.")]
    internal static partial void PasswordExpiredUnknownAge(ILogger logger, string subjectId);
}
