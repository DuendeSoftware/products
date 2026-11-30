// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.CommandLine;

namespace Duende.Storage.CliPlugin.Commands;

/// <summary>
/// Provides the <c>duende storage verify</c> command.
/// </summary>
/// <remarks>
/// The command exits with 0 when the schema is current and valid, and with 2 when verification
/// completes and a migration is pending. A behind schema can have reported structural differences;
/// run <c>duende storage migrate</c> next. Migration verifies the schema after applying updates and
/// can still fail if discrepancies remain. Exit code 1 means verification failed, the database
/// schema is newer than this tool supports, or the current schema has structural differences.
/// </remarks>
internal static class VerifyCommand
{
    internal static Command Create()
    {
        var command = new Command("verify",
            "Check the Duende Storage schema without changing the database. " +
            "Exit codes: 0 = ready to deploy (schema current and valid); " +
            "2 = migration pending after verification completes; run 'duende storage migrate' before deploying; " +
            "1 = error (verification failed, schema newer than this tool, or current schema has structural differences).");
        var options = new StorageCommandOptions(command, "verify");

        command.SetAction(async (parseResult, ct) =>
        {
            var arguments = await options.ResolveAsync(parseResult);
            if (arguments is null)
            {
                return 1;
            }

            return await VerifyHandler.RunAsync(
                arguments.Value.Provider, arguments.Value.ConnectionString, arguments.Value.SchemaName, ct);
        });

        return command;
    }
}
