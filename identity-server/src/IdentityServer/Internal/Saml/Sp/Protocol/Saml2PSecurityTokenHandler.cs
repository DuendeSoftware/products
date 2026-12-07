// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.
using System.Security.Claims;
using Duende.IdentityServer.Internal.Saml.Sp.Configuration;
using Duende.IdentityServer.Internal.Saml.Sp.Exceptions;
using Duende.IdentityServer.Internal.Saml.Sp.Helpers;
using Duende.IdentityServer.Services;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Tokens.Saml2;

namespace Duende.IdentityServer.Internal.Saml.Sp.Protocol
{
    /// <summary>
    /// Somewhat ugly subclassing to be able to access some methods that are protected
    /// on Saml2SecurityTokenHandler. The public interface of Saml2SecurityTokenHandler
    /// expects the actual assertion to be signed, which is not always the case when
    /// using Saml2-P. The assertion can be embedded in a signed response. Or the signing
    /// could be handled at transport level.
    /// </summary>
    internal class Saml2PSecurityTokenHandler : Saml2SecurityTokenHandler
    {
        public Saml2PSecurityTokenHandler() : this(null)
        {
            // backward compatibility = null spOptions
        }

        private readonly SPOptions _spOptions;

        public Saml2PSecurityTokenHandler(SPOptions spOptions)
        {
            _spOptions = spOptions;
            Serializer = new Saml2PSerializer(spOptions);
        }

        // TODO: needed with Microsoft.identitymodel?
        /// <summary>
        /// Process authentication statement from SAML assertion. WIF chokes if the authentication statement 
        /// contains a DeclarationReference, so we clear this out before calling the base method
        /// http://referencesource.microsoft.com/#System.IdentityModel/System/IdentityModel/Tokens/Saml2SecurityTokenHandler.cs,1970
        /// </summary>
        /// <param name="statement">Authentication statement</param>
        /// <param name="subject">Claim subject</param>
        /// <param name="issuer">Assertion Issuer</param>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Design", "CA1062:Validate arguments of public methods", MessageId = "1")]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Design", "CA1062:Validate arguments of public methods", MessageId = "0")]
        protected override void ProcessAuthenticationStatement(Saml2AuthenticationStatement statement, ClaimsIdentity subject, string issuer)
        {
            if (statement.AuthenticationContext != null)
            {
                statement.AuthenticationContext.DeclarationReference = null;
            }
            base.ProcessAuthenticationStatement(statement, subject, issuer);

            if (statement.SessionIndex != null)
            {
                var nameIdClaim = subject.FindFirst(ClaimTypes.NameIdentifier);

                if (nameIdClaim != null)
                {
                    subject.AddClaim(
                        new Claim(
                            Saml2ClaimTypes.LogoutNameIdentifier,
                            DelimitedString.Join(
                                nameIdClaim.Properties.GetValueOrEmpty(ClaimProperties.SamlNameIdentifierNameQualifier),
                                nameIdClaim.Properties.GetValueOrEmpty(ClaimProperties.SamlNameIdentifierSPNameQualifier),
                                nameIdClaim.Properties.GetValueOrEmpty(ClaimProperties.SamlNameIdentifierFormat),
                                nameIdClaim.Properties.GetValueOrEmpty(ClaimProperties.SamlNameIdentifierSPProvidedId),
                                nameIdClaim.Value),
                            null,
                            issuer));
                }

                subject.AddClaim(
                    new Claim(Saml2ClaimTypes.SessionIndex, statement.SessionIndex, null, issuer));
            }
        }

        // Microsoft's ValidateToken runs its own replay check, which serializes the token back and fails on optional
        // values, and never calls IReplayCache. Use ValidateTokenAsync.
        public override ClaimsPrincipal ValidateToken(string token, TokenValidationParameters validationParameters, out Microsoft.IdentityModel.Tokens.SecurityToken validatedToken) =>
            throw new NotSupportedException("Use ValidateTokenAsync, which checks for assertion replay.");

        internal async Task<(ClaimsPrincipal Principal, Saml2SecurityToken Token)> ValidateTokenAsync(string token, TokenValidationParameters validationParameters, IReplayCache replayCache, Ct ct)
        {
            var samlToken = ReadSaml2Token(token);

            ValidateConditions(samlToken, validationParameters);
            ValidateSubject(samlToken, validationParameters);
            ValidateBearerConfirmation(samlToken, validationParameters);

            var issuer = ValidateIssuer(samlToken.Issuer, samlToken, validationParameters);

            // Just using the assertion id for token replay. As that is part of the signed value it cannot
            // be altered by someone replaying the token.
            // Remember the id for twice the clock skew after NotOnOrAfter, longer than the checks above accept the
            // assertion, so a cache that expires entries a little early or runs on another clock can't open a replay window.
            var notOnOrAfter = samlToken.Assertion.Conditions.NotOnOrAfter.Value;
            var assertionId = samlToken.Assertion.Id.Value;
            if (await replayCache.ExistsAsync(ReplayCachePurpose, assertionId, ct))
            {
                throw new Saml2ResponseFailedValidationException("The assertion was already used.");
            }

            await replayCache.AddAsync(ReplayCachePurpose, assertionId, DateTimeUtil.Add(notOnOrAfter, validationParameters.ClockSkew * 2), ct);

            // ValidateIssuerSecurityKey not called - we have our own signature validation.

            var identity = CreateClaimsIdentity(samlToken, issuer, validationParameters);

            if (validationParameters.SaveSigninToken)
            {
                identity.BootstrapContext = samlToken;
            }

            return (new ClaimsPrincipal(identity), samlToken);
        }
        private static readonly Uri bearerUri = new Uri("urn:oasis:names:tc:SAML:2.0:cm:bearer");

        internal const string AssertionConsumerServiceUrlKey = "Duende.Saml2.AssertionConsumerServiceUrl";
        internal const string ExpectedInResponseToKey = "Duende.Saml2.ExpectedInResponseTo";
        private const string ReplayCachePurpose = "Saml2AssertionReplay-";

        protected override void ValidateSubject(Saml2SecurityToken samlToken, TokenValidationParameters validationParameters)
        {
            base.ValidateSubject(samlToken, validationParameters);

            if (!samlToken.Assertion.Subject.SubjectConfirmations.Any())
            {
                throw new Saml2ResponseFailedValidationException("No subject confirmation method found.");
            }

            if (!samlToken.Assertion.Subject.SubjectConfirmations.Any(sc => sc.Method == bearerUri))
            {
                throw new Saml2ResponseFailedValidationException("Only assertions with subject confirmation method \"bearer\" are supported.");
            }
        }

        // saml-profiles-2.0-os 4.1.4.3: the SP must verify Recipient, NotOnOrAfter and InResponseTo of the bearer confirmation.
        private void ValidateBearerConfirmation(Saml2SecurityToken samlToken, TokenValidationParameters validationParameters)
        {
            var assertionConsumerServiceUrl = (Uri)validationParameters.PropertyBag[AssertionConsumerServiceUrlKey];
            var expectedInResponseTo = (string)validationParameters.PropertyBag[ExpectedInResponseToKey];
            var now = (_spOptions?.TimeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

            foreach (var confirmation in samlToken.Assertion.Subject.SubjectConfirmations)
            {
                var data = confirmation.SubjectConfirmationData;
                if (confirmation.Method != bearerUri || data == null)
                {
                    continue;
                }

                var isForThisAcs = IsSameUrl(data.Recipient, assertionConsumerServiceUrl);
                var isNotExpired = data.NotOnOrAfter.HasValue && data.NotOnOrAfter.Value > now - validationParameters.ClockSkew;
                var answersExpectedRequest = data.InResponseTo?.Value == expectedInResponseTo;

                if (isForThisAcs && isNotExpired && answersExpectedRequest)
                {
                    return;
                }
            }

            throw new Saml2ResponseFailedValidationException(
                "No bearer subject confirmation matches this assertion consumer service url, "
                + "is unexpired and answers the expected request.");
        }

        private static bool IsSameUrl(Uri recipient, Uri expected) =>
            recipient != null && recipient.IsAbsoluteUri
            && Uri.Compare(expected, recipient, UriComponents.HttpRequestUrl, UriFormat.SafeUnescaped, StringComparison.Ordinal) == 0;
    }
}
