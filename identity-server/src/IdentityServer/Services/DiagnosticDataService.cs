// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.


#nullable enable

using System.Buffers;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Duende.IdentityServer.Services;

public class DiagnosticDataService
{
    private readonly DateTime _serverStartTime;
    private readonly IEnumerable<IDiagnosticEntry> _entries;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    internal DiagnosticDataService(DateTime serverStartTime, IEnumerable<IDiagnosticEntry> entries, TimeProvider timeProvider, ILogger logger)
    {
        _serverStartTime = serverStartTime;
        _entries = entries;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ReadOnlyMemory<byte>> GetJsonBytesAsync(Ct ct)
    {
        var bufferWriter = new ArrayBufferWriter<byte>();
        await using var writer = new Utf8JsonWriter(bufferWriter, new JsonWriterOptions { Indented = false });

        writer.WriteStartObject();

        var diagnosticContext = new DiagnosticContext(_serverStartTime, _timeProvider.GetUtcNow().UtcDateTime);
        List<string>? failedEntries = null;

        foreach (var diagnosticEntry in _entries)
        {
            var entryBufferWriter = new ArrayBufferWriter<byte>();
            var entryTypeName = diagnosticEntry.GetType().Name;
            try
            {
                await using (var entryWriter = new Utf8JsonWriter(entryBufferWriter, new JsonWriterOptions { Indented = false }))
                {
                    entryWriter.WriteStartObject();
                    await diagnosticEntry.WriteAsync(diagnosticContext, entryWriter);
                    entryWriter.WriteEndObject();
                    await entryWriter.FlushAsync(ct);
                }

                // Parsing (and copying into the shared writer) happens inside the same failure boundary as
                // WriteAsync: an entry that returns normally but writes malformed or incomplete JSON must be
                // reported as failed too, not abort the whole summary.
                using var entryDocument = JsonDocument.Parse(entryBufferWriter.WrittenMemory);
                foreach (var property in entryDocument.RootElement.EnumerateObject())
                {
                    property.WriteTo(writer);
                }
            }
#pragma warning disable CA1031 // Do not catch general exception types: an entry's failure must never abort the rest of the summary, and must never surface its exception message (it may contain secrets such as connection strings).
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.DiagnosticEntryFailed(ex, entryTypeName);
                failedEntries ??= [];
                failedEntries.Add(entryTypeName);
            }
#pragma warning restore CA1031
        }

        if (failedEntries is not null)
        {
            writer.WriteStartArray("FailedDiagnosticEntries");
            foreach (var failedEntry in failedEntries)
            {
                writer.WriteStringValue(failedEntry);
            }
            writer.WriteEndArray();
        }

        writer.WriteEndObject();

        await writer.FlushAsync(ct);

        return bufferWriter.WrittenMemory;
    }

    public async Task<string> GetJsonStringAsync(Ct ct)
    {
        var bytes = await GetJsonBytesAsync(ct);
        return Encoding.UTF8.GetString(bytes.Span);
    }
}
