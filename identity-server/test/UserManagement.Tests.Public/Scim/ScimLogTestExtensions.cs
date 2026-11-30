// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.Platform.UserManagement.Scim;

internal static class ScimLogTestExtensions
{
    /// <summary>
    /// Gets a snapshot of captured log records whose category matches the full name of <typeparamref name="TCategory"/>.
    /// </summary>
    /// <typeparam name="TCategory">The category type used by the logger, typically the class under test.</typeparam>
    /// <param name="services">The service provider of the fixture or server that captured the logs.</param>
    /// <returns>The matching records in capture order, including all captured log levels.</returns>
    /// <remarks>
    /// Register fake logging with <c>services.AddFakeLogging()</c> before starting the fixture or server.
    /// Each call takes a new snapshot without clearing the collector; later records are not added to the returned list.
    /// </remarks>
    /// <example>
    /// <code>
    /// var records = fixture.Services.Logs&lt;ScimDiagnosticsFilter&gt;();
    /// var request = records.Single(record => record.Level == LogLevel.Debug);
    /// </code>
    /// </example>
    public static IReadOnlyList<FakeLogRecord> Logs<TCategory>(this IServiceProvider services) =>
        services.GetRequiredService<FakeLogCollector>().GetSnapshot()
            .Where(r => r.Category == typeof(TCategory).FullName)
            .ToList();
}
