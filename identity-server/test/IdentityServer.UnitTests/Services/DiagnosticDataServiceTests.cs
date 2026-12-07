// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Text;
using System.Text.Json;
using Duende.IdentityServer.Licensing.V2.Diagnostics;
using Duende.IdentityServer.Services;
using Microsoft.Extensions.Logging.Testing;

namespace IdentityServer.UnitTests.Services;

public class DiagnosticDataServiceTests
{
    private readonly Ct _ct = TestContext.Current.CancellationToken;
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly FakeLogger<DiagnosticDataService> _logger = new();

    [Fact]
    public async Task GetJsonBytesAsync_WithNoEntries_ShouldReturnEmptyJsonObject()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>();
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        json.ShouldBe("{}");
    }

    [Fact]
    public async Task GetJsonBytesAsync_WithSingleEntry_ShouldReturnValidJson()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("TestProperty", "TestValue")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.GetProperty("TestProperty").GetString().ShouldBe("TestValue");
    }

    [Fact]
    public async Task GetJsonBytesAsync_WithMultipleEntries_ShouldIncludeAllEntries()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Property1", "Value1"),
            new TestDiagnosticEntry("Property2", "Value2"),
            new TestDiagnosticEntry("Property3", "Value3")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.GetProperty("Property1").GetString().ShouldBe("Value1");
        jsonDoc.RootElement.GetProperty("Property2").GetString().ShouldBe("Value2");
        jsonDoc.RootElement.GetProperty("Property3").GetString().ShouldBe("Value3");
    }

    [Fact]
    public async Task GetJsonBytesAsync_ShouldPassCorrectDiagnosticContext()
    {
        var serverStartTime = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(-5);
        var capturedContext = new TestDiagnosticEntry.ContextCapture();
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("TestProperty", "TestValue", capturedContext)
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        await service.GetJsonBytesAsync(_ct);

        capturedContext.Context.ShouldNotBeNull();
        capturedContext.Context.ServerStartTime.ShouldBe(serverStartTime);
        capturedContext.Context.CurrentSeverTime.ShouldBeGreaterThanOrEqualTo(serverStartTime);
    }

    [Fact]
    public async Task GetJsonBytesAsync_ShouldProduceCompactJson()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Property1", "Value1"),
            new TestDiagnosticEntry("Property2", "Value2")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        json.ShouldNotContain("\n");
        json.ShouldNotContain("\r");
        json.ShouldNotContain("  ");
    }

    [Fact]
    public async Task GetJsonStringAsync_WithNoEntries_ShouldReturnEmptyJsonObject()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>();
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonStringAsync(_ct);

        result.ShouldBe("{}");
    }

    [Fact]
    public async Task GetJsonStringAsync_WithSingleEntry_ShouldReturnValidJson()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("TestProperty", "TestValue")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonStringAsync(_ct);

        var jsonDoc = JsonDocument.Parse(result);
        jsonDoc.RootElement.GetProperty("TestProperty").GetString().ShouldBe("TestValue");
    }

    [Fact]
    public async Task GetJsonStringAsync_WithMultipleEntries_ShouldIncludeAllEntries()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Property1", "Value1"),
            new TestDiagnosticEntry("Property2", "Value2"),
            new TestDiagnosticEntry("Property3", "Value3")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonStringAsync(_ct);

        var jsonDoc = JsonDocument.Parse(result);
        jsonDoc.RootElement.GetProperty("Property1").GetString().ShouldBe("Value1");
        jsonDoc.RootElement.GetProperty("Property2").GetString().ShouldBe("Value2");
        jsonDoc.RootElement.GetProperty("Property3").GetString().ShouldBe("Value3");
    }

    [Fact]
    public async Task GetJsonStringAsync_ShouldReturnUtf8EncodedString()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Property", "Value with émojis 🎉")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonStringAsync(_ct);

        var jsonDoc = JsonDocument.Parse(result);
        jsonDoc.RootElement.GetProperty("Property").GetString().ShouldBe("Value with émojis 🎉");
    }

    [Fact]
    public async Task GetJsonStringAsync_ShouldMatchGetJsonBytesAsync()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Property1", "Value1"),
            new TestDiagnosticEntry("Property2", "Value2")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var stringResult = await service.GetJsonStringAsync(_ct);
        var bytesResult = await service.GetJsonBytesAsync(_ct);
        var stringFromBytes = Encoding.UTF8.GetString(bytesResult.Span);

        stringResult.ShouldBe(stringFromBytes);
    }

    [Fact]
    public async Task GetJsonBytesAsync_WithComplexEntry_ShouldWriteNestedObjects()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new ComplexTestDiagnosticEntry()
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        var complex = jsonDoc.RootElement.GetProperty("ComplexData");
        complex.GetProperty("StringValue").GetString().ShouldBe("test");
        complex.GetProperty("NumberValue").GetInt32().ShouldBe(42);
        complex.GetProperty("BoolValue").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task GetJsonBytesAsync_WithAsyncEntry_ShouldHandleAsyncWrites()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new AsyncTestDiagnosticEntry()
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.GetProperty("AsyncData").GetString().ShouldBe("async value");
    }

    [Fact]
    public async Task Failing_entry_is_logged_and_other_entries_are_still_written()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Before", "Value1"),
            new ThrowingTestDiagnosticEntry(),
            new TestDiagnosticEntry("After", "Value2")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.GetProperty("Before").GetString().ShouldBe("Value1");
        jsonDoc.RootElement.GetProperty("After").GetString().ShouldBe("Value2");
        jsonDoc.RootElement.GetProperty("FailedDiagnosticEntries").EnumerateArray().Select(e => e.GetString())
            .ShouldBe([nameof(ThrowingTestDiagnosticEntry)]);

        _logger.Collector.GetSnapshot().ShouldContain(entry => entry.Exception is InvalidOperationException);
        json.ShouldNotContain(ThrowingTestDiagnosticEntry.SecretMessage);
    }

    [Fact]
    public async Task Failing_entry_does_not_write_partial_json()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new PartiallyWritingThrowingDiagnosticEntry()
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.TryGetProperty("PartialProperty", out _).ShouldBeFalse();
        jsonDoc.RootElement.GetProperty("FailedDiagnosticEntries").EnumerateArray().Select(e => e.GetString())
            .ShouldBe([nameof(PartiallyWritingThrowingDiagnosticEntry)]);
    }

    [Fact]
    public async Task Entry_writing_malformed_json_is_reported_as_failed()
    {
        var serverStartTime = DateTime.UtcNow.AddMinutes(-5);
        var entries = new List<IDiagnosticEntry>
        {
            new TestDiagnosticEntry("Before", "Value1"),
            new MalformedJsonDiagnosticEntry(),
            new TestDiagnosticEntry("After", "Value2")
        };
        var service = new DiagnosticDataService(serverStartTime, entries, _timeProvider, _logger);

        var result = await service.GetJsonBytesAsync(_ct);

        var json = Encoding.UTF8.GetString(result.Span);
        var jsonDoc = JsonDocument.Parse(json);
        jsonDoc.RootElement.GetProperty("Before").GetString().ShouldBe("Value1");
        jsonDoc.RootElement.GetProperty("After").GetString().ShouldBe("Value2");
        jsonDoc.RootElement.GetProperty("FailedDiagnosticEntries").EnumerateArray().Select(e => e.GetString())
            .ShouldBe([nameof(MalformedJsonDiagnosticEntry)]);

        _logger.Collector.GetSnapshot().ShouldContain(entry => entry.Exception is JsonException);
    }

    // Test helper classes
    private class TestDiagnosticEntry : IDiagnosticEntry
    {
        private readonly string _propertyName;
        private readonly string _propertyValue;
        private readonly ContextCapture _contextCapture;

        public TestDiagnosticEntry(string propertyName, string propertyValue, ContextCapture contextCapture = null)
        {
            _propertyName = propertyName;
            _propertyValue = propertyValue;
            _contextCapture = contextCapture;
        }

        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
        {
            if (_contextCapture != null)
            {
                _contextCapture.Context = context;
            }
            writer.WriteString(_propertyName, _propertyValue);
            return Task.CompletedTask;
        }

        public class ContextCapture
        {
            public DiagnosticContext Context { get; set; }
        }
    }

    private class ComplexTestDiagnosticEntry : IDiagnosticEntry
    {
        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
        {
            writer.WritePropertyName("ComplexData");
            writer.WriteStartObject();
            writer.WriteString("StringValue", "test");
            writer.WriteNumber("NumberValue", 42);
            writer.WriteBoolean("BoolValue", true);
            writer.WriteEndObject();
            return Task.CompletedTask;
        }
    }

    private class ThrowingTestDiagnosticEntry : IDiagnosticEntry
    {
        public const string SecretMessage = "connection string: super-secret";

        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer) => throw new InvalidOperationException(SecretMessage);
    }

    private class PartiallyWritingThrowingDiagnosticEntry : IDiagnosticEntry
    {
        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
        {
            writer.WriteString("PartialProperty", "partial value");
            throw new InvalidOperationException("boom");
        }
    }

    private class MalformedJsonDiagnosticEntry : IDiagnosticEntry
    {
        public Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
        {
            // Returns normally (does not throw) but writes a value that is not valid JSON, simulating a bug
            // in an entry's own serialization. The service must still report this as a failed entry rather
            // than let the broken JSON abort the whole summary.
            writer.WritePropertyName("PartialProperty");
            writer.WriteRawValue("not valid json", skipInputValidation: true);
            return Task.CompletedTask;
        }
    }

    private class AsyncTestDiagnosticEntry : IDiagnosticEntry
    {
        public async Task WriteAsync(DiagnosticContext context, Utf8JsonWriter writer)
        {
            await Task.Delay(1);
            writer.WriteString("AsyncData", "async value");
        }
    }
}
