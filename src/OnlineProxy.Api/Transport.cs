using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>
/// Sends one HTTP request. The default is <see cref="HttpClientTransport"/>; tests use a fake or
/// <see cref="MockOnlineProxy"/>. A transport only moves bytes: status codes, JSON and errors are the client's job.
/// </summary>
public interface ITransport
{
    /// <summary>Send <paramref name="request"/> and return the status, headers and body. Throw on network failure.</summary>
    Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken cancellationToken);
}

/// <summary>One HTTP request built by <see cref="OnlineProxyClient"/>.</summary>
public sealed class TransportRequest
{
    /// <summary>Creates the request.</summary>
    public TransportRequest(string method, Uri url, IReadOnlyDictionary<string, string> headers, string? body)
    {
        Method = method;
        Url = url;
        Headers = headers;
        Body = body;
    }

    /// <summary><c>GET</c>, <c>POST</c> or <c>PUT</c>.</summary>
    public string Method { get; }

    /// <summary>Absolute URL including the query string.</summary>
    public Uri Url { get; }

    /// <summary>Request headers (<c>Accept</c>, <c>User-Agent</c>, <c>Authorization</c>, <c>Content-Type</c> for a body).</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>JSON body, <c>null</c> when there is none.</summary>
    public string? Body { get; }
}

/// <summary>HTTP status, headers and body of a response.</summary>
public sealed class TransportResponse
{
    private static readonly IReadOnlyDictionary<string, string> NoHeaders = new Dictionary<string, string>();

    /// <summary>Creates the response from raw bytes. Header names are matched case-insensitively.</summary>
    public TransportResponse(int status, byte[] content, IReadOnlyDictionary<string, string>? headers = null)
    {
        Status = status;
        Content = content;
        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers ?? NoHeaders) copy[header.Key] = header.Value;
        Headers = copy;
    }

    /// <summary>Creates the response from a text body (UTF-8).</summary>
    public TransportResponse(int status, string body, IReadOnlyDictionary<string, string>? headers = null)
        : this(status, Encoding.UTF8.GetBytes(body), headers) { }

    /// <summary>HTTP status code.</summary>
    public int Status { get; }

    /// <summary>Response headers; names are case-insensitive, repeated values joined with <c>", "</c>.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>Response body bytes.</summary>
    public byte[] Content { get; }

    /// <summary>Response body as UTF-8 text.</summary>
    public string Body => Encoding.UTF8.GetString(Content);
}

/// <summary>
/// The default transport, on <see cref="HttpClient"/>. Pass your own <see cref="HttpClient"/> for a proxy,
/// custom TLS or <c>IHttpClientFactory</c>; the client applies its own per-request timeout on top.
/// </summary>
public sealed class HttpClientTransport : ITransport
{
    // One shared HttpClient for every client built without a transport: no socket exhaustion.
    private static readonly Lazy<HttpClient> SharedClient = new Lazy<HttpClient>(CreateSharedClient);

    private readonly HttpClient _http;

    /// <summary>Creates the transport on <paramref name="httpClient"/>, or on a shared default client when <c>null</c>.</summary>
    public HttpClientTransport(HttpClient? httpClient = null)
    {
        _http = httpClient ?? SharedClient.Value;
    }

    // The client applies its own timeout per request. On .NET 8 pooled connections are recycled so DNS changes are seen.
    private static HttpClient CreateSharedClient()
    {
#if NET5_0_OR_GREATER
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        return new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
#else
        return new HttpClient { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
#endif
    }

    /// <inheritdoc />
    public async Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
        string? contentType = null;
        foreach (var header in request.Headers)
        {
            if (string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) contentType = header.Value;
            else message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        if (request.Body != null)
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8);
            message.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType ?? "application/json");
        }

        using var response = await _http.SendAsync(message, cancellationToken).ConfigureAwait(false);
#if NET5_0_OR_GREATER
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
#else
        var body = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
#endif
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers.Concat(response.Content.Headers)) headers[header.Key] = string.Join(", ", header.Value);
        return new TransportResponse((int)response.StatusCode, body, headers);
    }
}
