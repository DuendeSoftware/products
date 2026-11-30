// Copyright (c) Duende Software. All rights reserved.
// See LICENSE in the project root for license information.

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Duende.Platform.UserManagement.Scim.Compatibility;

internal enum IdentityProvider
{
    Entra,
    Okta
}

internal sealed class RecordedScimRequest(IdentityProvider provider, JsonNode recording)
{
    private const string MatchesPresent = "<present>";
    private const string MatchesAbsent = "<absent>";
    private const string MatchesAnyInteger = "<integer>";
    private const string MatchesAnyArray = "<array>";

    private readonly Dictionary<string, string> _actualIdsByRecordedId = [];

    public static RecordedScimRequest Load(IdentityProvider provider, string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Scim", "Compatibility", provider.ToString(), fileName);
        return new RecordedScimRequest(provider, JsonNode.Parse(File.ReadAllText(path))!);
    }

    public RecordedScimRequest WithId(string recordedId, string actualId)
    {
        _actualIdsByRecordedId[recordedId] = actualId;
        return this;
    }

    public IdentityProvider Provider => provider;

    public HttpRequestMessage CreateRequest()
    {
        var recordedRequest = recording["request"]!;
        var request = new HttpRequestMessage(
            new HttpMethod(recordedRequest["method"]!.GetValue<string>()),
            new Uri(ReplaceIds(recordedRequest["path"]!.GetValue<string>()), UriKind.Relative));

        if (recordedRequest["headers"]?["User-Agent"] is { } userAgent)
        {
            _ = request.Headers.TryAddWithoutValidation("User-Agent", userAgent.GetValue<string>());
        }

        if (recordedRequest["body"] is { } body)
        {
            request.Content = new StringContent(ReplaceIds(body.ToJsonString()), Encoding.UTF8,
                ScimHttpClient.ScimContentType);
        }

        return request;
    }

    public void AssertExpectedResponse(HttpResponseMessage response, JsonNode? body)
    {
        var expect = recording["expect"]!;
        var shownBody = body?.ToJsonString() ?? "<no body>";

        var expectedStatuses = expect["status"] is JsonArray statusArray
            ? statusArray.Select(status => status!.GetValue<int>()).ToArray()
            : [expect["status"]!.GetValue<int>()];
        expectedStatuses.ShouldContain((int)response.StatusCode, $"status of the response with body {shownBody}");
        if (response.StatusCode == HttpStatusCode.NoContent && body is null)
        {
            return;
        }

        body.ShouldNotBeNull($"a {(int)response.StatusCode} response returns the resource");

        var expectedFields = (JsonObject)JsonNode.Parse(ReplaceIds(expect["fields"]!.ToJsonString()))!;
        foreach (var (path, expected) in expectedFields)
        {
            var matches = Select(body, path);
            var message = $"{path} in response body {shownBody}";

            switch (expected?.GetValueKind() == JsonValueKind.String ? expected.GetValue<string>() : null)
            {
                case MatchesPresent:
                    matches.ShouldNotBeEmpty(message);
                    matches.ShouldAllBe(match => !IsEmpty(match), message);
                    break;
                case MatchesAbsent:
                    matches.ShouldBeEmpty(message);
                    break;
                case MatchesAnyInteger:
                    matches.Count.ShouldBe(1, message);
                    matches[0]!.GetValueKind().ShouldBe(JsonValueKind.Number, message);
                    matches[0]!.GetValue<double>().ShouldBe(Math.Floor(matches[0]!.GetValue<double>()), message);
                    break;
                case MatchesAnyArray:
                    matches.Count.ShouldBe(1, message);
                    matches[0]!.GetValueKind().ShouldBe(JsonValueKind.Array, message);
                    break;
                default:
                    var actual = path.Contains("[*]", StringComparison.Ordinal)
                        ? new JsonArray(matches.Select(match => match?.DeepClone()).ToArray())
                        : matches.Count == 1
                            ? matches[0]
                            : null;
                    JsonNode.DeepEquals(actual, expected).ShouldBeTrue(
                        $"{message}: expected {expected?.ToJsonString()} but found {actual?.ToJsonString() ?? "no single value"}");
                    break;
            }
        }
    }

    private string ReplaceIds(string text)
    {
        foreach (var (recordedId, actualId) in _actualIdsByRecordedId)
        {
            text = text.Replace(recordedId, actualId, StringComparison.Ordinal);
        }

        return text;
    }

    private static bool IsEmpty(JsonNode? node) => node switch
    {
        null => true,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>().Length == 0,
        JsonArray array => array.Count == 0,
        JsonObject obj => obj.Count == 0,
        _ => false
    };
    private static List<JsonNode?> Select(JsonNode? root, string path)
    {
        var current = new List<JsonNode?> { root };
        var position = 1;
        while (position < path.Length)
        {
            if (path[position] == '.')
            {
                var end = path.IndexOfAny(['.', '['], position + 1);
                end = end < 0 ? path.Length : end;
                current = SelectProperty(current, path[(position + 1)..end]);
                position = end;
                continue;
            }

            var close = path.IndexOf(']', position);
            var selector = path[(position + 1)..close];
            current = selector switch
            {
                "*" => [.. current.SelectMany(node => node is JsonArray array ? array : [])],
                _ when selector.StartsWith('\'') => SelectProperty(current, selector.Trim('\'')),
                _ when selector.StartsWith("?(@.", StringComparison.Ordinal) => SelectWhere(current, selector),
                _ =>
                [
                    .. current.Select(node => node is JsonArray array ? array[int.Parse(selector)] : null)
                        .Where(node => node is not null)
                ]
            };
            position = close + 1;
        }

        return current;
    }

    private static List<JsonNode?> SelectProperty(List<JsonNode?> nodes, string name) =>
    [
        .. nodes.Select(node => node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) ? value : null)
            .Where(value => value is not null)
    ];

    private static List<JsonNode?> SelectWhere(List<JsonNode?> nodes, string selector)
    {
        var condition = selector["?(@.".Length..^1].Split("==", 2);
        var property = condition[0];
        var value = condition[1].Trim('\'');
        return
        [
            .. nodes
                .SelectMany(node => node is JsonArray array ? array : [])
                .Where(element => element is JsonObject obj
                                  && obj.TryGetPropertyValue(property, out var actual)
                                  && actual?.GetValueKind() == JsonValueKind.String
                                  && actual.GetValue<string>() == value)
        ];
    }
}
