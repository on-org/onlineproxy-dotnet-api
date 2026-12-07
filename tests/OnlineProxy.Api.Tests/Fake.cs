using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary>A canned answer: a JSON (or raw) body with a status and headers, or an exception thrown by the transport.</summary>
internal sealed class Reply
{
    private Reply(int status, byte[] body, Dictionary<string, string>? headers, Exception? error)
    {
        Status = status;
        Body = body;
        Headers = headers;
        Error = error;
    }

    internal int Status { get; }

    internal byte[] Body { get; }

    internal Dictionary<string, string>? Headers { get; }

    internal Exception? Error { get; }

    internal static Reply Json(string json, int status = 200, Dictionary<string, string>? headers = null) =>
        new Reply(status, System.Text.Encoding.UTF8.GetBytes(json), headers, null);

    /// <summary>A capture from <c>spec/captures/</c> as the body.</summary>
    internal static Reply Fixture(string name, int status = 200, Dictionary<string, string>? headers = null) => Json(Fake.Fixture(name), status, headers);

    internal static Reply Raw(byte[] body, int status = 200, Dictionary<string, string>? headers = null) => new Reply(status, body, headers, null);

    internal static Reply Raw(string body, int status, Dictionary<string, string>? headers = null) =>
        Raw(System.Text.Encoding.UTF8.GetBytes(body), status, headers);

    internal static Reply Empty(int status = 204) => new Reply(status, Array.Empty<byte>(), null, null);

    internal static Reply Throw(Exception error) => new Reply(0, Array.Empty<byte>(), null, error);
}

/// <summary>Transport that answers <see cref="Reply"/>s in order and records every request.</summary>
internal sealed class FakeTransport : ITransport
{
    private readonly Queue<Reply> _replies;

    internal FakeTransport(IEnumerable<Reply> replies) => _replies = new Queue<Reply>(replies);

    internal List<TransportRequest> Calls { get; } = new List<TransportRequest>();

    /// <summary>The only call made; fails when there were more or none.</summary>
    internal TransportRequest Last
    {
        get
        {
            Assert.Single(Calls);
            return Calls[0];
        }
    }

    public Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken cancellationToken)
    {
        Calls.Add(request);
        if (_replies.Count == 0) throw new InvalidOperationException("unexpected request " + request.Url);
        var reply = _replies.Dequeue();
        if (reply.Error != null) throw reply.Error;
        return Task.FromResult(new TransportResponse(reply.Status, reply.Body, reply.Headers));
    }
}

internal static class Fake
{
    /// <summary>Client with token <c>test-key</c> on <c>https://api.test/api/</c> over a fake transport.</summary>
    internal static (OnlineProxyClient Client, FakeTransport Transport) Client(params Reply[] replies) => Client(null, replies);

    internal static (OnlineProxyClient Client, FakeTransport Transport) Client(Action<OnlineProxyClientOptions>? configure, params Reply[] replies)
    {
        var transport = new FakeTransport(replies);
        var options = new OnlineProxyClientOptions { ApiKey = "test-key", BaseUrl = "https://api.test/api/", Transport = transport };
        configure?.Invoke(options);
        return (new OnlineProxyClient(options), transport);
    }

    /// <summary>Query of a call as <c>(key, value)</c> pairs in order (repeated keys stay).</summary>
    internal static List<(string, string)> Query(TransportRequest call) =>
        call.Url.Query.TrimStart('?').Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split(new[] { '=' }, 2))
            .Select(p => (Uri.UnescapeDataString(p[0]), p.Length > 1 ? Uri.UnescapeDataString(p[1]) : ""))
            .ToList();

    /// <summary>Path of a call relative to the fake base <c>https://api.test/api/</c>.</summary>
    internal static string Path(TransportRequest call) => call.Url.AbsolutePath.Substring("/api/".Length);

    /// <summary>The JSON body of a call, compact, for comparison with an expected JSON string.</summary>
    internal static string? Body(TransportRequest call) => call.Body == null ? null : JsonNode.Parse(call.Body)!.ToJsonString();

    /// <summary><paramref name="json"/> re-serialized compactly.</summary>
    internal static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();

    internal static string Fixture(string name) => File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "fixtures", name + ".json"));

    /// <summary>
    /// Asserts that <paramref name="model"/>, serialized with the wire names (snake_case), is the JSON
    /// <paramref name="expected"/>: same keys, same values (numbers by value). Proves the model keeps every field.
    /// </summary>
    internal static void Same(string expected, object? model)
    {
        var actual = JsonSerializer.SerializeToNode(model, Options);
        var want = JsonNode.Parse(expected);
        Assert.True(Equal(want, actual), $"expected {want?.ToJsonString()}\n  actual {actual?.ToJsonString()}");
    }

    /// <summary>A model serialized with the wire names, to compare two models by value.</summary>
    internal static string Wire(object? model) => JsonSerializer.Serialize(model, Options);

    /// <summary>The <c>data</c> of a capture, as JSON.</summary>
    internal static string Data(string name) => JsonNode.Parse(Fixture(name))!["data"]!.ToJsonString();

    private static bool Equal(JsonNode? a, JsonNode? b)
    {
        if (a == null || b == null) return a == null && b == null;
        if (a is JsonObject oa && b is JsonObject ob)
        {
            return oa.Count == ob.Count && oa.All(p => ob.TryGetPropertyValue(p.Key, out var v) && Equal(p.Value, v));
        }
        if (a is JsonArray aa && b is JsonArray ab) return aa.Count == ab.Count && aa.Zip(ab, Equal).All(x => x);
        if (a.GetValueKind() == JsonValueKind.Number && b.GetValueKind() == JsonValueKind.Number) return a.GetValue<decimal>() == b.GetValue<decimal>();
        return a.ToJsonString() == b.ToJsonString();
    }

    private static readonly JsonSerializerOptions Options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}
