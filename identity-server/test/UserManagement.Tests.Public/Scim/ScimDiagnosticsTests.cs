// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Duende.IdentityServer.DataExtensions;
using Duende.Platform.UserManagement.Scim.Groups;
using Duende.Spaces;
using Duende.UserManagement;
using Duende.UserManagement.Scim.Internal;
using Duende.UserManagement.Scim.Internal.Endpoints.Bulk;
using Duende.UserManagement.Scim.Internal.Endpoints.Groups;
using Duende.UserManagement.Scim.Internal.Endpoints.Users;
using Duende.UserManagement.TestIsolation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Duende.Platform.UserManagement.Scim;

public sealed class ScimDiagnosticsTests(ITestOutputHelper output, WebServerFixture serverFixture)
    : IAsyncDisposable
{
    private readonly ScimFixture Fixture = new(output, serverFixture);

    private async Task InitializeWithFakeLoggingAsync(
        bool throwOnBadRequest = false,
        LogLevel minimumLevel = LogLevel.Trace)
    {
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddFakeLogging();
            _ = services.AddLogging(builder => builder.SetMinimumLevel(minimumLevel));
            _ = services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = throwOnBadRequest);
        };

        await Fixture.InitializeAsync();
    }

    [Theory]
    [InlineData("truncated object", "{\"password\":\"S3cret-Value!\",", "[unparseable body")]
    [InlineData("wrong value type", "{\"userName\":123,\"password\":\"S3cret-Value!\"}", "[partially read body")]
    public async Task Framework_binding_failures_are_logged_without_changing_the_response(
        string scenario,
        string json,
        string expectedLog)
    {
        _ = scenario;
        await InitializeWithFakeLoggingAsync();

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();

        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        records.Single(r => r.Level == LogLevel.Information).Message.ShouldContain("400");
        var request = records.Single(r => r.Level == LogLevel.Debug);
        request.Message.ShouldContain(expectedLog);
        records.ShouldAllBe(r => !r.Message.Contains("S3cret-Value!", StringComparison.Ordinal));
        records.Single(r => r.Level == LogLevel.Trace).Message.ShouldContain(expectedLog);
    }

    [Fact]
    public async Task Framework_binding_exception_is_not_replaced_by_a_scim_response()
    {
        Exception? unhandled = null;
        Fixture.OnUnhandledException = exception => unhandled = exception;
        await InitializeWithFakeLoggingAsync(throwOnBadRequest: true);

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent("{\"password\":\"S3cret-Value!\",", Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _ = unhandled.ShouldBeOfType<BadHttpRequestException>();
        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        records.Single(r => r.Level == LogLevel.Information).Message.ShouldContain("400");
        records.ShouldContain(r => r.Level == LogLevel.Debug &&
            r.Message.Contains("BadHttpRequestException", StringComparison.Ordinal));
        var request = records.Single(r => r.Level == LogLevel.Debug &&
            r.Message.Contains("[unparseable body", StringComparison.Ordinal));
        request.Message.ShouldNotContain("S3cret-Value!");
    }

    [Fact]
    public async Task Body_without_content_type_retains_the_framework_415()
    {
        await InitializeWithFakeLoggingAsync();

        var content = new ByteArrayContent("{\"userName\":\"frank\"}"u8.ToArray());
        content.Headers.ContentType = null;
        var response = await Fixture.Client.PostAsync(ScimHttpClient.UsersRoute, content);

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        records.Single(r => r.Level == LogLevel.Information).Message.ShouldContain("415");
        records.Single(r => r.Level == LogLevel.Debug).Message.ShouldContain("[body not read]");
    }

    [Fact]
    public async Task Request_body_is_not_buffered_when_debug_logging_is_disabled()
    {
        var requestBodyCanSeek = true;
        await using var server = new KestrelBasedTestServer(
            "scim-diagnostics-no-debug",
            serverFixture,
            output,
            configureServices: services =>
            {
                _ = services.AddFakeLogging();
                _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Information));
                _ = services.AddAuthentication();
            },
            configurePipeline: app =>
            {
                var group = app.MapGroup("/scim-diagnostics-no-debug");
                ScimDiagnosticsFilter.Apply(group);
                _ = group.MapPost("", (HttpContext context) =>
                {
                    requestBodyCanSeek = context.Request.Body.CanSeek;
                    return Results.Ok();
                });
            });
        await server.StartAsync();

        using var response = await server.Client.PostAsync(
            "/scim-diagnostics-no-debug",
            new StringContent("request-body"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        requestBodyCanSeek.ShouldBeFalse();
        server.Services.GetRequiredService<FakeLogCollector>().GetSnapshot()
            .ShouldNotContain(r => r.Category == typeof(ScimDiagnosticsFilter).FullName &&
                r.Level == LogLevel.Debug);
    }

    [Theory]
    [InlineData("UTF-8 Debug", false, LogLevel.Debug)]
    [InlineData("UTF-16 Debug", true, LogLevel.Debug)]
    [InlineData("UTF-8 Trace", false, LogLevel.Trace)]
    [InlineData("UTF-16 Trace", true, LogLevel.Trace)]
    public async Task Request_body_structure_is_logged_at_debug_and_values_at_trace(
        string scenario,
        bool useUtf16,
        LogLevel minimumLevel)
    {
        _ = scenario;
        await InitializeWithFakeLoggingAsync(minimumLevel: minimumLevel);
        Fixture.Client.SetBearerToken(ScimFixture.CreateTokenWithCustomClaims(
            new Claim("scope", "scim"),
            new Claim("client_id", "entra-provisioning")));

        var json = JsonSerializer.Serialize(new
        {
            schemas = new[] { ScimHttpClient.UserSchemaUrn },
            userName = "alice",
            password = "S3cret-Value!"
        });
        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent(json, useUtf16 ? Encoding.Unicode : Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.Content.Headers.ContentType?.MediaType.ShouldBe(ScimHttpClient.ScimContentType);
        var record = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Debug);
        record.Message.ShouldContain("POST");
        record.Message.ShouldContain("entra-provisioning");
        record.Message.ShouldContain("\"userName\":\"string\"");
        record.Message.ShouldContain("\"password\":\"string\"");
        record.Message.ShouldNotContain("alice");
        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        records.ShouldAllBe(r => !r.Message.Contains("S3cret-Value!", StringComparison.Ordinal));

        if (minimumLevel == LogLevel.Trace)
        {
            var values = records.Single(r => r.Level == LogLevel.Trace);
            values.Message.ShouldContain("\"userName\":\"alice\"");
            values.Message.ShouldContain(ScimLogRedactor.RedactedValue);
        }
        else
        {
            records.ShouldNotContain(r => r.Level == LogLevel.Trace);
        }
    }

    [Fact]
    public async Task Debug_logging_does_not_change_success_for_unpaired_unicode()
    {
        await InitializeWithFakeLoggingAsync();

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent(
                $"{{\"schemas\":[\"{ScimHttpClient.UserSchemaUrn}\"],\"userName\":\"unicode-safe\",\"id\":\"\\uD800\"}}",
                Encoding.UTF8,
                ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Debug);
        request.Message.ShouldContain("\"id\":\"string\"");
        request.Message.ShouldNotContain("\\uD800");
        Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Trace)
            .Message.ShouldContain("[unparseable body");
    }

    [Fact]
    public async Task Request_body_logging_uses_host_json_options()
    {
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddFakeLogging();
            _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace));
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.AllowTrailingCommas = true);
        };
        await Fixture.InitializeAsync();

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent(
                $"{{\"schemas\":[\"{ScimHttpClient.UserSchemaUrn}\"],\"userName\":\"trailing-comma-user\",}}",
                Encoding.UTF8,
                ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Trace);
        request.Message.ShouldContain("\"userName\":\"trailing-comma-user\"");
        request.Message.ShouldNotContain("[unparseable body");
    }

    [Fact]
    public async Task Bodies_deeper_than_the_logging_limit_do_not_change_request_acceptance()
    {
        Fixture.ConfigureServices = services =>
        {
            _ = services.AddFakeLogging();
            _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace));
            services.ConfigureHttpJsonOptions(options => options.SerializerOptions.MaxDepth = 128);
        };

        await Fixture.InitializeAsync();
        var nestedValue = string.Concat(Enumerable.Repeat("{\"nested\":", 63)) +
            "{\"password\":\"Deep-Secret!\"}" + new string('}', 63);

        var json = $"{{\"schemas\":[\"{ScimHttpClient.UserSchemaUrn}\"],\"userName\":\"deep-json-user\",\"meta\":{nestedValue}}}";

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            new StringContent(json, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>()
            .Where(r => r.Level is LogLevel.Debug or LogLevel.Trace)
            .ToList();

        records.Count.ShouldBe(2);
        foreach (var request in records)
        {
            request.Message.ShouldContain($"[unparseable body, {Encoding.UTF8.GetByteCount(json)} bytes]");
            request.Message.ShouldNotContain("Deep-Secret!");
            request.Message.ShouldNotContain("deep-json-user");
        }
    }

    [Fact]
    public async Task Decompressed_request_body_is_logged_as_structure()
    {
        await using var server = new KestrelBasedTestServer(
            "scim-decompression",
            serverFixture,
            output,
            configureServices: services =>
            {
                _ = services.AddFakeLogging();
                _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Debug));
                _ = services.AddAuthentication();
                _ = services.AddRequestDecompression();
            },
            configurePipeline: app =>
            {
                _ = app.UseRequestDecompression();
                var group = app.MapGroup("/scim-decompression");
                ScimDiagnosticsFilter.Apply(group);
                _ = group.MapPost("", (JsonElement body) =>
                    Results.Ok(body.GetProperty("userName").GetString()));
            });

        await server.StartAsync();
        var jsonBytes = """{"userName":"alice","password":"S3cret-Value!"}"""u8.ToArray();
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(jsonBytes);
        }

        var payload = compressed.ToArray();
        payload.Length.ShouldBeGreaterThan(jsonBytes.Length);
        using var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue(ScimHttpClient.ScimContentType);
        content.Headers.ContentEncoding.Add("gzip");

        using var response = await server.Client.PostAsync("/scim-decompression", content);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var request = server.Services.Logs<ScimDiagnosticsFilter>()
            .Single(r => r.Level == LogLevel.Debug);

        request.Message.ShouldContain("\"userName\":\"string\"");
        request.Message.ShouldContain("\"password\":\"string\"");
        request.Message.ShouldNotContain("S3cret-Value!");
    }

    [Fact]
    public async Task Bulk_request_body_is_redacted_when_an_operation_fails()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.BulkRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
                Operations = new[]
                {
                    new
                    {
                        method = "POST",
                        path = "/Users",
                        bulkId = "u1",
                        data = new
                        {
                            schemas = new[] { ScimHttpClient.UserSchemaUrn },
                            userName = "bulk-debug-user",
                            password = "Bulk-Secret!"
                        }
                    }
                }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken),
            cancellationToken: TestContext.Current.CancellationToken);

        body.RootElement.GetProperty("Operations")[0]
            .GetProperty("status")
            .GetString()
            .ShouldBe("400");

        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Trace);
        request.Message.ShouldContain("\"userName\":\"bulk-debug-user\"");
        request.Message.ShouldContain(ScimLogRedactor.RedactedValue);
        request.Message.ShouldNotContain("Bulk-Secret!");
    }

    [Fact]
    public async Task Patch_with_duplicate_mixed_case_paths_redacts_ambiguous_value()
    {
        await InitializeWithFakeLoggingAsync();

        var (createResponse, createdBody) = await Fixture.Client.CreateUserAsync("duplicate-path-user");
        string userId;
        using (createResponse)
        using (createdBody)
        {
            createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            userId = ScimHttpClient.GetUserId(createdBody);
        }

        const string sentinel = "DuplicatePathSecret!";
        var payload = $$"""
            {"schemas":["{{ScimHttpClient.PatchOpSchemaUrn}}"],"Operations":[{"op":"replace","path":"displayName","PATH":null,"value":"{{sentinel}}"}]}
            """;

        using var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{userId}",
            new StringContent(payload, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>()
            .Single(r => r.Level == LogLevel.Trace &&
                r.Message.Contains($"/Users/{userId}", StringComparison.Ordinal));
        request.Message.ShouldContain(ScimLogRedactor.RedactedValue);
        request.Message.ShouldNotContain(sentinel);
    }

    [Fact]
    public async Task Bulk_patch_with_duplicate_mixed_case_paths_redacts_ambiguous_value()
    {
        await InitializeWithFakeLoggingAsync();

        var (createResponse, createdBody) = await Fixture.Client.CreateUserAsync("duplicate-bulk-path-user");
        string userId;
        using (createResponse)
        using (createdBody)
        {
            createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
            userId = ScimHttpClient.GetUserId(createdBody);
        }

        const string sentinel = "DuplicateBulkPathSecret!";
        var payload = $$$"""
            {
              "schemas": ["{{{ScimHttpClient.BulkRequestSchemaUrn}}}"],
              "Operations": [
                {
                  "method": "PATCH",
                  "path": "/Users/{{{userId}}}",
                  "data": {
                    "schemas": ["{{{ScimHttpClient.PatchOpSchemaUrn}}}"],
                    "Operations": [
                      {
                        "op": "replace",
                        "path": "displayName",
                        "PATH": null,
                        "value": "{{{sentinel}}}"
                      }
                    ]
                  }
                }
              ]
            }
            """;

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.BulkRoute,
            new StringContent(payload, Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken),
            cancellationToken: TestContext.Current.CancellationToken);
        body.RootElement.GetProperty("Operations")[0]
            .GetProperty("status")
            .GetString()
            .ShouldBe("400");

        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>()
            .Single(r => r.Level == LogLevel.Trace && r.Message.Contains("/scim/Bulk", StringComparison.Ordinal));
        request.Message.ShouldContain(ScimLogRedactor.RedactedValue);
        request.Message.ShouldNotContain(sentinel);
    }

    [Fact]
    public async Task Bulk_patch_with_missing_op_redacts_ambiguous_value()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.BulkRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
                Operations = new[]
                {
                    new
                    {
                        method = "PATCH",
                        path = "/Users/nonexistent-user",
                        data = new
                        {
                            schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                            Operations = new[]
                            {
                                new { value = "S3cret!" }
                            }
                        }
                    }
                }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var request = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Trace);
        request.Message.ShouldContain(ScimLogRedactor.RedactedValue);
        request.Message.ShouldNotContain("S3cret!");
    }

    [Fact]
    public async Task Request_and_failure_logs_include_the_current_space()
    {
        var spaceId = SpaceId.New();
        await using var server = new KestrelBasedTestServer(
            "scim-space-diagnostics",
            serverFixture,
            output,
            configureServices: services =>
            {
                _ = services.AddFakeLogging();
                _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace));
                _ = services.AddAuthentication();
                _ = services.AddSingleton<ISpaceContextAccessor>(new FixedSpaceContextAccessor(spaceId));
            },
            configurePipeline: app =>
            {
                var group = app.MapGroup("/scim-space-diagnostics");
                ScimDiagnosticsFilter.Apply(group);
                _ = group.MapGet("", () => Results.StatusCode(StatusCodes.Status400BadRequest));
            });

        await server.StartAsync();

        var response = await server.Client.GetAsync("/scim-space-diagnostics");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var records = server.Services.Logs<ScimDiagnosticsFilter>();

        records.Single(r => r.Level == LogLevel.Debug).Message.ShouldContain(spaceId.ToString());
        records.Single(r => r.Level == LogLevel.Information).Message.ShouldContain(spaceId.ToString());
    }

    [Fact]
    public async Task Request_is_logged_before_handler_completes_when_body_reader_was_already_created()
    {
        var handlerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishHandler = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new KestrelBasedTestServer(
            "scim-diagnostics",
            serverFixture,
            output,
            configureServices: services =>
            {
                _ = services.AddFakeLogging();
                _ = services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Debug));
                _ = services.AddAuthentication();
            },
            configurePipeline: app =>
            {
                _ = app.Use(async (context, next) =>
                {
                    _ = context.Request.BodyReader;
                    await next();
                });
                var group = app.MapGroup("/scim-timing");
                ScimDiagnosticsFilter.Apply(group);
                _ = group.MapPost("", async (JsonElement body) =>
                {
                    handlerStarted.SetResult();
                    await finishHandler.Task;
                    return Results.Ok();
                });
            });

        await server.StartAsync();

        using var content = new StringContent(
            """{"userName":"alice","password":"S3cret-Value!"}""",
            Encoding.UTF8,
            ScimHttpClient.ScimContentType);
        var request = server.Client.PostAsync("/scim-timing", content, TestContext.Current.CancellationToken);

        try
        {
            await handlerStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var record = server.Services.Logs<ScimDiagnosticsFilter>()
                .Single(r => r.Level == LogLevel.Debug);
            record.Message.ShouldContain("\"userName\":\"string\"");
            record.Message.ShouldContain("\"password\":\"string\"");
            record.Message.ShouldNotContain("S3cret-Value!");
        }
        finally
        {
            finishHandler.SetResult();
            using var response = await request;
        }
    }

    [Fact]
    public async Task Custom_scim_routes_and_metadata_errors_are_logged()
    {
        Fixture.ConfigureScimOptions = options =>
        {
            options.Route = "/custom/Users";
            options.GroupsRoute = "/custom/Groups";
            options.MetadataRoute = "/custom";
        };

        await InitializeWithFakeLoggingAsync();

        (await Fixture.Client.GetAsync("/custom/Users")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Fixture.Client.GetAsync("/custom/Groups")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Fixture.Client.GetAsync("/custom/ResourceTypes/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Fixture.Client.GetAsync("/not-scim")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        var requests = records.Where(r => r.Level == LogLevel.Debug).ToList();
        requests.Count.ShouldBe(3);
        requests.ShouldContain(r => r.Message.Contains("/custom/Users", StringComparison.Ordinal));
        requests.ShouldContain(r => r.Message.Contains("/custom/Groups", StringComparison.Ordinal));
        requests.ShouldContain(r => r.Message.Contains("/custom/ResourceTypes/missing", StringComparison.Ordinal));
        requests.ShouldContain(r => r.Message.Contains(SpaceId.Default.ToString(), StringComparison.Ordinal));

        var failure = records.Single(r => r.Level == LogLevel.Information);
        failure.Message.ShouldContain("404");
        failure.Message.ShouldContain("Resource type not found.");
    }

    [Fact]
    public async Task Bulk_request_rejected_before_binding_logs_one_413()
    {
        Fixture.ConfigureScimCapabilities = options => options.MaxBulkPayloadSize = 1;
        await InitializeWithFakeLoggingAsync();

        var response = await Fixture.Client.PostAsync(
            ScimHttpClient.BulkRoute,
            new StringContent("{}", Encoding.UTF8, ScimHttpClient.ScimContentType));

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        var records = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        var failure = records.Single(r => r.Level == LogLevel.Information);
        failure.Message.ShouldContain("413");
        failure.Message.ShouldContain("maxPayloadSize (1)");
        records.Single(r => r.Level == LogLevel.Debug).Message.ShouldContain("[body not read]");
    }

    [Fact]
    public async Task Patch_validation_failure_logs_failed_request_and_patch_validation_events()
    {
        await InitializeWithFakeLoggingAsync();
        var id = await Fixture.CreateUserAsync("bob");

        var response = await Fixture.Client.PatchAsync(
            $"{ScimHttpClient.UsersRoute}/{id}",
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.PatchOpSchemaUrn },
                Operations = new[]
                {
                    new { op = "replace", path = "userName", value = "bob-updated" },
                    new { op = "frobnicate", path = "userName", value = "x" }
                }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var failed = Fixture.Services.Logs<ScimDiagnosticsFilter>().Single(r => r.Level == LogLevel.Information);
        failed.Message.ShouldContain("400");
        failed.Message.ShouldContain("invalidValue");
        failed.Message.ShouldContain("Unsupported operation 'frobnicate'");

        var processorLogs = Fixture.Services.Logs<ScimUserCommandProcessor>();
        processorLogs.ShouldContain(r => r.Level == LogLevel.Information &&
            r.Message.Contains($"SCIM patch user {id}: validation failed", StringComparison.Ordinal));

        processorLogs.ShouldContain(r => r.Level == LogLevel.Trace &&
            r.Message.Contains("processed 'replace' for 'userName'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Group_patch_validation_failure_logs_at_information()
    {
        await InitializeWithFakeLoggingAsync();
        var createdGroup = await Fixture.GroupClient.CreateGroupAsync("patch-log-group");
        using var createResponse = createdGroup.Response;
        using var body = createdGroup.Body;
        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = ScimGroupHttpClient.GetGroupId(body);

        using var response = await Fixture.GroupClient.PatchAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/{id}",
            ScimGroupHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimGroupHttpClient.PatchOpSchemaUrn },
                Operations = new[] { new { op = "frobnicate", path = "displayName", value = "x" } }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        Fixture.Services.Logs<ScimGroupCommandProcessor>().ShouldContain(r =>
            r.Level == LogLevel.Information &&
            r.Message.Contains($"SCIM patch group {id}: validation failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Bulk_operation_warning_includes_operation_context_and_scim_error()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.BulkRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.BulkRequestSchemaUrn },
                Operations = new[]
                {
                    new
                    {
                        method = "POST",
                        path = "/Users",
                        bulkId = "failed-user",
                        data = new { schemas = new[] { ScimHttpClient.UserSchemaUrn } }
                    }
                }
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var warning = Fixture.Services.Logs<ScimBulkEndpoint>()
            .Single(r => r.Level == LogLevel.Warning);

        warning.Message.ShouldContain("operation 0");
        warning.Message.ShouldContain("POST");
        warning.Message.ShouldContain("/Users");
        warning.Message.ShouldContain("failed-user");
        warning.Message.ShouldContain("invalidValue");
        warning.Message.ShouldContain("userName is required");
    }

    [Fact]
    public async Task Missing_scim_scope_logs_required_and_token_scopes_at_debug()
    {
        await InitializeWithFakeLoggingAsync();
        Fixture.Client.SetBearerToken(ScimFixture.CreateAccessToken("openid", "profile"));

        using var response = await Fixture.Client.GetAsync(ScimHttpClient.UsersRoute);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var warning = Fixture.Services.Logs<ScimScopeAuthorizationHandler>()
            .Single(r => r.Level == LogLevel.Debug);

        warning.Message.ShouldContain("scim");
        warning.Message.ShouldContain("scim.read");
        warning.Message.ShouldContain("openid");
        warning.Message.ShouldContain("profile");
    }

    [Fact]
    public async Task Undefined_attribute_log_lists_all_names_without_changing_the_mapping_error()
    {
        await InitializeWithFakeLoggingAsync(minimumLevel: LogLevel.Information);

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.UserSchemaUrn },
                userName = "unknown-attribute-user",
                firstUnknown = "first-value",
                secondUnknown = "second-value"
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var responseBody = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        responseBody.RootElement.GetProperty("detail").GetString()
            .ShouldBe("Attribute 'firstUnknown' is not defined in the schema.");

        var mappingLog = Fixture.Services.Logs<ScimUserCommandProcessor>()
            .Single(r => r.Message.StartsWith("SCIM request contains undefined attributes", StringComparison.Ordinal));

        mappingLog.Message.ShouldContain("firstUnknown");
        mappingLog.Message.ShouldContain("secondUnknown");
        mappingLog.Message.ShouldNotContain("first-value");
        mappingLog.Message.ShouldNotContain("second-value");
    }

    [Fact]
    public async Task Trace_user_search_request_logs_filter_and_other_values()
    {
        await InitializeWithFakeLoggingAsync();
        const string sentinel = "SearchFilterSentinel";
        var filter = $"userName eq \"{sentinel}\"";

        using var response = await Fixture.Client.PostAsync(
            $"{ScimHttpClient.UsersRoute}/.search",
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn },
                filter,
                sortBy = "userName",
                count = 7
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertSearchFilterIsLogged(sentinel);
    }

    [Fact]
    public async Task Trace_group_search_request_logs_filter_and_other_values()
    {
        await InitializeWithFakeLoggingAsync();
        const string sentinel = "SearchFilterSentinel";
        var filter = $"displayName eq \"{sentinel}\"";

        using var response = await Fixture.GroupClient.PostAsync(
            $"{ScimGroupHttpClient.GroupsRoute}/.search",
            ScimGroupHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimGroupHttpClient.SearchRequestSchemaUrn },
                filter,
                sortBy = "displayName",
                count = 7
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertSearchFilterIsLogged(sentinel);
    }

    [Fact]
    public async Task Invalid_user_search_filter_remains_a_scim_error_with_parser_detail_logged()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            $"{ScimHttpClient.UsersRoute}/.search",
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.SearchRequestSchemaUrn },
                filter = "!!! invalid-filter",
                count = 7
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var responseBody = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        responseBody.RootElement.GetProperty("scimType").GetString().ShouldBe("invalidFilter");

        var filterFailure = Fixture.Services.Logs<ScimSearchUsersEndpoint>()
            .Single(r => r.Level == LogLevel.Information);

        filterFailure.Message.ShouldContain("FilterParseException");
        filterFailure.Message.ShouldContain("Invalid filter expression:");
    }

    private void AssertSearchFilterIsLogged(string sentinel)
    {
        var trace = Fixture.Services.Logs<ScimDiagnosticsFilter>()
            .Single(r => r.Level == LogLevel.Trace);

        trace.Message.ShouldContain(sentinel);
        trace.Message.ShouldContain("\"count\":7");
    }


    [Fact]
    public async Task Invalid_filter_value_parser_detail_is_logged()
    {
        await InitializeWithFakeLoggingAsync();
        const string sentinel = "FilterSecretSentinel";
        var filter = Uri.EscapeDataString($"userName eq \"safe\" {sentinel}");

        using var response = await Fixture.Client.GetAsync($"{ScimHttpClient.UsersRoute}?filter={filter}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var responseBody = await response.Content.ReadAsStringAsync();
        responseBody.ShouldContain(sentinel);

        var filterLog = Fixture.Services.Logs<ScimListUsersEndpoint>()
            .Single(r => r.Level == LogLevel.Information);

        filterLog.Message.ShouldContain("FilterParseException");
        filterLog.Message.ShouldContain("Invalid filter expression:");
        filterLog.Message.ShouldContain(sentinel);

        var requestFailure = Fixture.Services.Logs<ScimDiagnosticsFilter>()
            .Single(r => r.Level == LogLevel.Information);

        requestFailure.Message.ShouldContain("invalidFilter");
        requestFailure.Message.ShouldContain(sentinel);

        using var responseJson = JsonDocument.Parse(responseBody);
        var responseDetail = responseJson.RootElement.GetProperty("detail").GetString();
        filterLog.Message.ShouldContain(responseDetail!);
        requestFailure.Message.ShouldContain(responseDetail!);
    }

    [Fact]
    public async Task Create_user_logs_attribute_mapping_at_trace()
    {
        await InitializeWithFakeLoggingAsync();
        await Fixture.RegisterAttributeDefinitionAsync("department", ScalarDataType.String, "Department");
        await Fixture.RegisterAttributeDefinitionAsync("externalid", ScalarDataType.String, "External ID");

        var (response, body) = await Fixture.Client.CreateUserAsync(
            "carol",
            "ext-1",
            new { department = "Engineering" });

        using (response)
        using (body)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        var messages = Fixture.Services.Logs<ScimUserCommandProcessor>()
            .Where(r => r.Level == LogLevel.Trace)
            .Select(r => r.Message)
            .ToList();

        messages.ShouldContain("SCIM attribute 'userName' mapped to profile attribute 'username'");
        messages.ShouldContain("SCIM attribute 'department' mapped to profile attribute 'department'");
        messages.ShouldContain("SCIM attribute 'externalId' mapped to profile attribute 'externalid'");
    }

    [Fact]
    public async Task Create_user_validation_failure_logs_username()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.UserSchemaUrn },
                userName = "invalid-attribute-user",
                undefinedAttribute = "value"
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var log = Fixture.Services.Logs<ScimUserCommandProcessor>()
            .Single(r => r.Level == LogLevel.Information &&
                r.Message.Contains("SCIM create user validation failed", StringComparison.Ordinal));

        log.Message.ShouldContain("invalid-attribute-user");
    }

    [Fact]
    public async Task Create_user_with_undefined_external_id_logs_it_as_undefined_and_in_the_failure()
    {
        await InitializeWithFakeLoggingAsync();

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.UserSchemaUrn },
                userName = "external-id-user",
                externalId = "provider-id-42"
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var logs = Fixture.Services.Logs<ScimUserCommandProcessor>();
        logs.Single(r => r.Level == LogLevel.Information &&
                r.Message.StartsWith("SCIM request contains undefined attributes", StringComparison.Ordinal))
            .Message.ShouldContain("externalId");
        var failure = logs.Single(r => r.Level == LogLevel.Information &&
            r.Message.Contains("SCIM create user validation failed", StringComparison.Ordinal));
        failure.Message.ShouldContain("external-id-user");
        failure.Message.ShouldContain("provider-id-42");
    }

    [Fact]
    public async Task Create_user_conflict_logs_username()
    {
        await InitializeWithFakeLoggingAsync();

        var (firstResponse, firstBody) = await Fixture.Client.CreateUserAsync("duplicate-scim-user");
        using (firstResponse)
        using (firstBody)
        {
            firstResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using var response = await Fixture.Client.PostAsync(
            ScimHttpClient.UsersRoute,
            ScimHttpClient.ScimJsonContent(new
            {
                schemas = new[] { ScimHttpClient.UserSchemaUrn },
                userName = "duplicate-scim-user"
            }));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var log = Fixture.Services.Logs<ScimUserCommandProcessor>()
            .Single(r => r.Level == LogLevel.Information &&
                r.Message.Contains("SCIM create user conflict", StringComparison.Ordinal));

        log.Message.ShouldContain("duplicate-scim-user");
    }

    [Fact]
    public async Task Trace_logs_raw_filter_text_for_list_users_request()
    {
        await InitializeWithFakeLoggingAsync();
        const string filterText = "userName eq \"list-filter-user\"";

        using var response = await Fixture.Client.GetAsync(
            $"{ScimHttpClient.UsersRoute}?filter={Uri.EscapeDataString(filterText)}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var trace = Fixture.Services.Logs<ScimListUsersEndpoint>()
            .Single(r => r.Level == LogLevel.Trace);

        trace.Message.ShouldContain(filterText);
    }

    [Theory]
    [InlineData("POST", """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"urn-padded-password","urn:ietf:params:scim:schemas:core:2.0:User: password":"S3cret-Value!"}""")]
    [InlineData("PATCH", """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","value":{"urn:ietf:params:scim:schemas:core:2.0:User: password":"S3cret-Value!"}}]}""")]
    public async Task when_a_password_is_sent_under_a_schema_qualified_name_padded_after_the_colon_expect_it_redacted_from_the_request_logs(string method, string requestBody)
    {
        const string ClientPassword = "S3cret-Value!";
        await InitializeWithFakeLoggingAsync();
        var existingUserId = await Fixture.CreateUserAsync("urn-padded-password-existing");
        var usersEndpoint = method == "POST" ? ScimHttpClient.UsersRoute : $"{ScimHttpClient.UsersRoute}/{existingUserId}";
        using var request = new HttpRequestMessage(new HttpMethod(method), usersEndpoint)
        {
            Content = new StringContent(requestBody, Encoding.UTF8, ScimHttpClient.ScimContentType)
        };

        using var response = await Fixture.Client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"a {method} name with whitespace after the schema colon is not a SCIM attribute name");
        var diagnosticsRecords = Fixture.Services.Logs<ScimDiagnosticsFilter>();
        diagnosticsRecords.ShouldContain(record => record.Level == LogLevel.Trace,
            "the request body values are logged at Trace, a precondition for checking their redaction");
        diagnosticsRecords.ShouldAllBe(record => !record.Message.Contains(ClientPassword, StringComparison.Ordinal),
            $"a password sent under 'urn:...:User: password' in a rejected {method} must never reach the request logs");
    }

    private sealed class FixedSpaceContextAccessor(SpaceId spaceId) : ISpaceContextAccessor
    {
        public SpaceId GetSpaceId() => spaceId;

        public bool IsSpaceIdConfigured() => true;

        public IDisposable SetSpace(SpaceId spaceId)
        {
            _ = spaceId;
            throw new NotSupportedException();
        }
    }

    public ValueTask DisposeAsync() => Fixture.DisposeAsync();
}
