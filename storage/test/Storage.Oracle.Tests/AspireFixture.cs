// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Collections.Immutable;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Oracle.ManagedDataAccess.Client;

namespace Duende.Storage.Oracle;

public sealed class AspireFixture : IAsyncLifetime
{
    // Matches the deadline `warmup-oracle` (TestAppHost/Program.cs) gives the container to
    // become healthy, so a cold CI start has the same budget here as it does during warmup.
    private static readonly TimeSpan TotalDeadline = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan ConnectionRetryInterval = TimeSpan.FromSeconds(5);

    // Oracle's SYSTEM profile locks after FAILED_LOGIN_ATTEMPTS=10 wrong-password attempts.
    // We only ever use the correct password, so a wrong-password error (ORA-01017) means the
    // account genuinely isn't ready to accept it yet (password not set) or is misconfigured —
    // either way, retrying it many times risks tripping that counter together with Aspire's own
    // health-check logins (which also authenticate as SYSTEM). Give it a couple of tries in case
    // the error arrives right as the password is being set, then fail fast instead of grinding
    // toward the lockout. ORA-28000 (account locked) and connection-level errors are safe to
    // retry for the whole deadline: they don't count against the failed-login limit.
    private const int MaxInvalidCredentialAttempts = 3;

    private DistributedApplication? _app;

    public string ServerConnectionString { get; private set; } = null!;

    /// <summary>
    /// Connection string for a dedicated schema used by the smoke tests that need
    /// a stable connection string rather than a pooled one.
    /// </summary>
    public string ConnectionString { get; private set; } = null!;

    /// <summary>
    /// Provisions reusable schemas shared across all test classes in this collection.
    /// </summary>
    internal OracleTestDatabaseProvisioner DatabaseProvisioner { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        LogTimestamped("InitializeAsync starting");

        Environment.SetEnvironmentVariable("TESTAPPHOST_RESOURCES", "oracle");
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.TestAppHost>(ct);
        _app = await builder.BuildAsync(ct);
        await _app.StartAsync(ct);
        LogTimestamped($"StartAsync completed (elapsed {stopwatch.Elapsed})");

        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadlineCts.CancelAfter(TotalDeadline);

        // WatchAsync replays the current state to a new subscriber, so this doesn't hang when the
        // persistent container left by warmup is already healthy. FREEPDB1 itself is covered by the
        // SYSTEM login retry below: Aspire's only Oracle health check logs in to the root database.
        await WaitForHealthyAsync("oracle", stopwatch, deadlineCts.Token, ct);

        // Use the "oracledb" child resource (the FREEPDB1 pluggable database), not the
        // "oracle" server resource — the server's own connection string targets the CDB
        // root, where user/schema creation requires a "C##" prefix (ORA-65096).
        ServerConnectionString = (await _app.GetConnectionStringAsync("oracledb", deadlineCts.Token))!;

        DatabaseProvisioner = new OracleTestDatabaseProvisioner(ServerConnectionString);

        // Dedicated schema for the smoke tests (OracleStorageEngineTests) that need a
        // persistent connection string rather than a pooled one.
        var db = DatabaseProvisioner.Provision();
        await OpenFirstSystemConnectionAsync(db, stopwatch, deadlineCts.Token, ct);

        ConnectionString = db.ConnectionString;
    }

    private async Task WaitForHealthyAsync(string resourceName, System.Diagnostics.Stopwatch stopwatch, Ct ct, Ct outerCt)
    {
        var lastState = "unknown";
        var lastReportText = "(none)";

        void LogIfChanged(string state, ImmutableArray<HealthReportSnapshot> reports)
        {
            var reportText = string.Join(" | ", reports.Select(r =>
                $"{r.Name}={r.Status?.ToString() ?? "unknown"}" +
                (string.IsNullOrEmpty(r.Description) ? "" : $" ({r.Description})") +
                (string.IsNullOrEmpty(r.ExceptionText) ? "" : $" [exception: {r.ExceptionText}]")));

            if (state == lastState && reportText == lastReportText)
            {
                return;
            }

            lastState = state;
            lastReportText = reportText;
            LogTimestamped(
                $"{resourceName} state: {state}{(reportText.Length > 0 ? $"; health reports: {reportText}" : "")} (elapsed {stopwatch.Elapsed})");
        }

        try
        {
            await foreach (var notification in _app!.ResourceNotifications.WatchAsync(ct))
            {
                if (notification.Resource.Name != resourceName)
                {
                    continue;
                }

                LogIfChanged(notification.Snapshot.State?.Text ?? "unknown", notification.Snapshot.HealthReports);

                if (notification.Snapshot.HealthStatus == HealthStatus.Healthy)
                {
                    LogTimestamped($"{resourceName} is healthy (elapsed {stopwatch.Elapsed})");
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && !outerCt.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"{resourceName} did not become healthy within {TotalDeadline} (elapsed {stopwatch.Elapsed}). " +
                $"Last state: {lastState}. Last health reports: {lastReportText}.");
        }

        throw new InvalidOperationException($"{resourceName}'s notification stream ended before it became healthy.");
    }

    private async Task OpenFirstSystemConnectionAsync(
        ProvisionedTestDatabase db, System.Diagnostics.Stopwatch stopwatch, Ct deadlineCt, Ct outerCt)
    {
        LogTimestamped("opening first SYSTEM connection");
        var invalidCredentialAttempts = 0;

        // Retry only the SYSTEM login. Provisioning (CREATE USER + GRANT) runs once afterwards,
        // so a retry never meets a half-created user.
        while (true)
        {
            try
            {
                await using var connection = new OracleConnection(ServerConnectionString);
                await connection.OpenAsync(deadlineCt);
                LogTimestamped($"first SYSTEM connection succeeded (elapsed {stopwatch.Elapsed})");
                break;
            }
            catch (OracleException ex) when (IsRetryable(ex, ref invalidCredentialAttempts))
            {
                var csb = new OracleConnectionStringBuilder(ServerConnectionString);
                LogTimestamped(
                    $"first SYSTEM connection failed (elapsed {stopwatch.Elapsed}), retrying in {ConnectionRetryInterval}: " +
                    $"OracleException.Number={ex.Number}, DataSource={csb.DataSource}, UserID={csb.UserID}");

                try
                {
                    await Task.Delay(ConnectionRetryInterval, deadlineCt);
                }
                catch (OperationCanceledException) when (deadlineCt.IsCancellationRequested && !outerCt.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Could not open a SYSTEM connection to oracledb within {TotalDeadline} " +
                        $"(elapsed {stopwatch.Elapsed}). Last error: OracleException.Number={ex.Number}: {ex.Message}",
                        ex);
                }
            }
            catch (OracleException ex)
            {
                var csb = new OracleConnectionStringBuilder(ServerConnectionString);
                LogTimestamped(
                    $"first SYSTEM connection failed with a non-retryable error: OracleException.Number={ex.Number}, " +
                    $"DataSource={csb.DataSource}, UserID={csb.UserID}");
                throw;
            }
            catch (OperationCanceledException) when (deadlineCt.IsCancellationRequested && !outerCt.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Could not open a SYSTEM connection to oracledb within {TotalDeadline} (elapsed {stopwatch.Elapsed}).");
            }
        }

        try
        {
            await db.CreateAsync(deadlineCt);
        }
        catch (OperationCanceledException) when (deadlineCt.IsCancellationRequested && !outerCt.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Could not provision the smoke-test schema within {TotalDeadline} (elapsed {stopwatch.Elapsed}).");
        }
    }

    /// <summary>
    /// Decides whether a failed first SYSTEM connection is worth retrying.
    /// </summary>
    /// <remarks>
    /// ORA-28000 (account locked) and connection-level failures (no listener yet, service not
    /// registered yet, connection reset, timeout, ...) are safe to retry for the whole deadline:
    /// they never count toward Oracle's FAILED_LOGIN_ATTEMPTS limit for the SYSTEM profile. A
    /// wrong-password error (ORA-01017) does count, and Aspire's own health check also logs in as
    /// SYSTEM, so we only retry it a few times before giving up, instead of risking a lockout by
    /// polling it for the full 8 minutes.
    /// </remarks>
    private static bool IsRetryable(OracleException ex, ref int invalidCredentialAttempts)
    {
        const int OraAccountLocked = 28000;
        const int OraInvalidCredential = 1017;

        if (ex.Number == OraInvalidCredential)
        {
            invalidCredentialAttempts++;
            return invalidCredentialAttempts < MaxInvalidCredentialAttempts;
        }

        return ex.Number is OraAccountLocked
            // Managed driver socket/IO failures carry no ORA number.
            or 0
            // ORA-01033/01034/01089: instance starting up, not available, or shutting down.
            or 1033 or 1034 or 1089
            // ORA-12514/12528/12537/12541/12170/12545/12547: TNS no service yet, service blocked,
            // connection closed, no listener, connect timeout, host unreachable, lost contact.
            or 12514 or 12528 or 12537 or 12541 or 12170 or 12545 or 12547;
    }

    private static void LogTimestamped(string message) =>
        Console.WriteLine($"[{DateTimeOffset.UtcNow:O}] {message}");

    public async ValueTask DisposeAsync()
    {
        if (_app != null)
        {
            if (DatabaseProvisioner != null)
            {
                await DatabaseProvisioner.DropAllAsync();
            }

            await _app.DisposeAsync();
        }
    }
}
