// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

var isWarmup = args.Length > 0 && args[0] == "-warmup";

// Determine which resources to start. Sources (in priority order):
// 1. Warmup CLI args: `-warmup postgresql` or `-warmup sqlserver`
// 2. Environment variable: TESTAPPHOST_RESOURCES=postgresql or TESTAPPHOST_RESOURCES=sqlserver
// 3. Default: start all resources
var resources = isWarmup
    ? args.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase)
    : (Environment.GetEnvironmentVariable("TESTAPPHOST_RESOURCES") is { Length: > 0 } envValue
        ? envValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
        : []);
var startAll = resources.Count == 0;

var options = new DistributedApplicationOptions
{
    Args = isWarmup ? [] : args,
    DisableDashboard = isWarmup,
};

var builder = DistributedApplication.CreateBuilder(options);

// Aspire.Hosting.Testing (used by the test fixtures, not by `-warmup`) defaults
// "DcpPublisher:RandomizePorts" to true, so DCP ignores our explicit `port:` and
// binds a random host port instead. That changes the container's DCP lifecycle
// key (used to decide whether to reuse an existing persistent container), so the
// warmed-up container and the one the tests start never match and DCP recreates
// it every test run — which then races the Oracle fixture against a cold
// container (see AspireFixture's SYSTEM-connection retry loop). Force fixed,
// deterministic ports in both warmup and test runs so the lifecycle key — and
// the container — stay the same.
builder.Configuration["DcpPublisher:RandomizePorts"] = "false";

// Suppress default health check logs — they log full stack traces at Error level on every
// failed poll while containers are starting. WaitForHealthyAsync below logs a concise,
// change-only summary of each resource's health reports instead.
builder.Services.AddLogging(logging =>
{
    _ = logging.AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None);
    // Suppress noisy GSSAPI and checkpoint logs from the PostgreSQL container resource
    _ = logging.AddFilter("Duende.TestAppHost.Resources.postgresql", LogLevel.None);
});

// Use fixed passwords so the warmup step and test app agree on credentials
// when reusing persistent containers.
if (startAll || resources.Contains("sqlserver"))
{
    var sqlPassword = builder.AddParameter("sqlserver-password", "DuendeTests!1");
    _ = builder.AddSqlServer("sqlserver", sqlPassword, port: 37834)
        .WithLifetime(ContainerLifetime.Persistent)
        .WithContainerName("duende-storage-sqlserver");
}

if (startAll || resources.Contains("postgresql"))
{
    var pgPassword = builder.AddParameter("postgresql-password", "DuendeTests!1");
    _ = builder.AddPostgres("postgresql", password: pgPassword, port: 37833)
        .WithArgs(
            "-c", "max_connections=500", // increase max connections so fast concurrent execution of tests doesn't run out of connections
            "-c", "shared_buffers=512MB", // the primary cache for data (25% of total RAM is the rule of thumb)
            "-c", "work_mem=16MB") // memory per sort/join operation (useful for complex queries)
        .WithLifetime(ContainerLifetime.Persistent)
        .WithContainerName("duende-storage-postgresql");
}

if (startAll || resources.Contains("oracle"))
{
    var oraclePassword = builder.AddParameter("oracle-password", "DuendeTests1");
    // AddOracle's own connection string connects to the CDB root as SYSTEM, which cannot
    // create common users without a "C##" prefix (ORA-65096). Add the container's default
    // pluggable database (FREEPDB1) as a child resource so tests connect to a PDB instead,
    // where ordinary (non-common) user/schema creation is allowed.
    //
    // The lite image has the same database without the admin tools (RMAN, Data Pump, the installer),
    // and is about a quarter of the size, which matters on CI where every job downloads it.
    _ = builder.AddOracle("oracle", oraclePassword, port: 37835)
        .WithImageTag("23.26.1.0-lite")
        .WithLifetime(ContainerLifetime.Persistent)
        .WithContainerName("duende-storage-oracle")
        .AddDatabase("oracledb", "FREEPDB1");
}

var app = builder.Build();

if (isWarmup)
{
    await app.StartAsync();

    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Warmup");
    var notificationService = app.Services.GetRequiredService<ResourceNotificationService>();

    if (startAll || resources.Contains("sqlserver"))
    {
        await WaitForHealthyAsync("sqlserver");
    }

    if (startAll || resources.Contains("postgresql"))
    {
        await WaitForHealthyAsync("postgresql");
    }

    if (startAll || resources.Contains("oracle"))
    {
        await WaitForHealthyAsync("oracle");
    }

    await app.StopAsync();

    async Task WaitForHealthyAsync(string resourceName)
    {
        // For oracle, also watch the "oracledb" child resource (the FREEPDB1 pluggable
        // database) so a health-check failure there is visible too, even though we only
        // wait on `resourceName` itself — that's unchanged.
        var childResourceName = resourceName == "oracle" ? "oracledb" : null;

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var lastLogged = new Dictionary<string, string>();
        var lastReportText = new Dictionary<string, string>();

        void LogIfChanged(string name, string state, ImmutableArray<HealthReportSnapshot> reports)
        {
            var reportText = string.Join(" | ", reports.Select(r =>
                $"{r.Name}={r.Status?.ToString() ?? "unknown"}" +
                (string.IsNullOrEmpty(r.Description) ? "" : $" ({r.Description})") +
                (string.IsNullOrEmpty(r.ExceptionText) ? "" : $" [exception: {r.ExceptionText}]")));

            if (lastLogged.TryGetValue(name, out var previousState) && previousState == state &&
                lastReportText.TryGetValue(name, out var previousReportText) && previousReportText == reportText)
            {
                return;
            }

            lastLogged[name] = state;
            lastReportText[name] = reportText;
            logger.LogInformation(
                "[{Elapsed}] {Resource} state: {State}{HealthReports}",
                stopwatch.Elapsed, name, state, reportText.Length > 0 ? $"; health reports: {reportText}" : "");
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        System.Diagnostics.Stopwatch? lastUnlock = null;
        try
        {
            await foreach (var notification in notificationService.WatchAsync(cts.Token))
            {
                // Both Oracle health checks log in as SYSTEM, in parallel, and can start before the
                // image's setup has set the password. Their ORA-01017 failures can use up the DEFAULT
                // profile's 10 failed logins and lock SYSTEM for a day, so warmup would never recover.
                if (resourceName == "oracle" &&
                    (notification.Resource.Name == resourceName || notification.Resource.Name == childResourceName) &&
                    notification.Snapshot.HealthReports.Any(r => r.ExceptionText?.Contains("ORA-28000", StringComparison.Ordinal) == true) &&
                    (lastUnlock is null || lastUnlock.Elapsed > TimeSpan.FromSeconds(15)))
                {
                    lastUnlock = System.Diagnostics.Stopwatch.StartNew();
                    await UnlockOracleSystemAsync(cts.Token);
                }

                if (childResourceName != null && notification.Resource.Name == childResourceName)
                {
                    LogIfChanged(
                        childResourceName,
                        notification.Snapshot.State?.Text ?? "unknown",
                        notification.Snapshot.HealthReports);
                    continue;
                }

                if (notification.Resource.Name != resourceName)
                {
                    continue;
                }

                LogIfChanged(
                    resourceName,
                    notification.Snapshot.State?.Text ?? "unknown",
                    notification.Snapshot.HealthReports);

                if (notification.Snapshot.HealthStatus == HealthStatus.Healthy)
                {
                    logger.LogInformation(
                        "{Resource} is healthy (took {Elapsed})", resourceName, stopwatch.Elapsed);
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            logger.LogError(
                "{Resource} did not become healthy within 8 minutes (elapsed {Elapsed}). " +
                "Last state: {State}. Last health reports: {HealthReports}",
                resourceName,
                stopwatch.Elapsed,
                lastLogged.GetValueOrDefault(resourceName, "unknown"),
                lastReportText.GetValueOrDefault(resourceName, "(none)"));
            Environment.Exit(1);
        }
    }

    // This is a throwaway test database, so lifting the failed-login limit is fine. Connects as
    // SYSDBA through the container's OS authentication, which needs no password and isn't locked.
    async Task UnlockOracleSystemAsync(Ct ct)
    {
        const string script = """
            ALTER PROFILE DEFAULT LIMIT FAILED_LOGIN_ATTEMPTS UNLIMITED;
            ALTER USER SYSTEM ACCOUNT UNLOCK;
            ALTER SESSION SET CONTAINER = FREEPDB1;
            ALTER PROFILE DEFAULT LIMIT FAILED_LOGIN_ATTEMPTS UNLIMITED;
            ALTER USER SYSTEM ACCOUNT UNLOCK;
            EXIT;
            """;

        logger.LogWarning("SYSTEM is locked (ORA-28000); unlocking it and lifting FAILED_LOGIN_ATTEMPTS");
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo("docker", "exec -i duende-storage-oracle sqlplus -S / as sysdba")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = System.Diagnostics.Process.Start(startInfo)!;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            await process.StandardInput.WriteAsync(script);
            process.StandardInput.Close();
            await process.WaitForExitAsync(ct);
            logger.LogWarning(
                "Unlock finished with exit code {ExitCode}: {Output}{Error}",
                process.ExitCode, await stdout, await stderr);
        }
#pragma warning disable CA1031 // The unlock is best effort; the health wait decides the outcome
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning("Unlock failed: {Message}", ex.Message);
        }
    }
}
else
{
    await app.RunAsync();
}
