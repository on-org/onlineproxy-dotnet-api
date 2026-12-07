using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>Options of <see cref="OnlineProxyClient"/>. Every property is optional.</summary>
public sealed class OnlineProxyClientOptions
{
    /// <summary>
    /// API token (<c>&lt;id&gt;|&lt;secret&gt;</c>), sent as <c>Authorization: Bearer &lt;ApiKey&gt;</c>, never in the URL.
    /// Not needed for <see cref="ClientApi.RotateAsync"/>, <see cref="SaleApi.CatalogAsync"/>, <see cref="SaleApi.CountriesAsync"/>.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>API root; the client appends <c>client/v1/…</c> or <c>v1/…</c>. Trailing slash optional. <c>null</c>: <see cref="OnlineProxyClient.DefaultBaseUrl"/>.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Language of server messages (<c>lang</c> query parameter), e.g. <c>en</c>, <c>ru</c>. Sent only when set.</summary>
    public string? Lang { get; set; }

    /// <summary>Per-request timeout. Default 30 s; <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> disables it.</summary>
    public TimeSpan Timeout { get; set; } = OnlineProxyClient.DefaultTimeout;

    /// <summary>Transport. <c>null</c>: <see cref="HttpClientTransport"/> on a shared <see cref="System.Net.Http.HttpClient"/>.</summary>
    public ITransport? Transport { get; set; }

    internal OnlineProxyClientOptions Copy() => (OnlineProxyClientOptions)MemberwiseClone();
}

/// <summary>The one JSON request function the sections call: <paramref name="path"/> is relative to the base URL (<c>client/v1/balance</c>, <c>v1/sale/pools</c>).</summary>
internal delegate Task<JsonElement> RequestFn(string method, string path, Query? query, object? body, bool auth, CancellationToken cancellationToken);

/// <summary>Same, for a file answer (<c>vpn-config</c>).</summary>
internal delegate Task<VpnConfig> DownloadFn(string path, CancellationToken cancellationToken);

/// <summary>
/// OnlineProxy API client. Thread-safe; create one and reuse it.
/// <code>
/// var client = new OnlineProxyClient(Environment.GetEnvironmentVariable("ONLINEPROXY_KEY"));
/// var balance = await client.Client.BalanceAsync();
/// </code>
/// </summary>
public sealed class OnlineProxyClient
{
    /// <summary>Default API root.</summary>
    public const string DefaultBaseUrl = "https://onlineproxy.io/api/";

    /// <summary>Package version, sent in <c>User-Agent: onlineproxy-dotnet-api/&lt;Version&gt;</c>.</summary>
    public const string Version = "1.0.0";

    /// <summary>Default per-request timeout, 30 s.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private const int BodyExcerpt = 500;
    private const string UserAgent = "onlineproxy-dotnet-api/" + Version;

    private static readonly Regex FilenamePattern = new Regex("filename\\*?=(?:UTF-8'')?\"?([^\";]+)\"?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly IReadOnlyDictionary<int, string> Reasons = new Dictionary<int, string>
    {
        [400] = "Bad Request",
        [401] = "Unauthorized",
        [403] = "Forbidden",
        [404] = "Not Found",
        [422] = "Unprocessable Entity",
        [429] = "Too Many Requests",
        [456] = "Banned",
        [500] = "Internal Server Error",
        [502] = "Bad Gateway",
        [503] = "Service Unavailable",
    };

    private readonly string? _apiKey;
    private readonly Uri _baseUrl;
    private readonly string? _lang;
    private readonly TimeSpan _timeout;
    private readonly ITransport _transport;

    /// <summary>Client with an API token and the default options.</summary>
    public OnlineProxyClient(string? apiKey) : this(new OnlineProxyClientOptions { ApiKey = apiKey }) { }

    /// <summary>Client with <paramref name="options"/>; <c>null</c> means all defaults (no token).</summary>
    public OnlineProxyClient(OnlineProxyClientOptions? options = null)
    {
        options ??= new OnlineProxyClientOptions();
        _apiKey = string.IsNullOrEmpty(options.ApiKey) ? null : options.ApiKey;
        var baseUrl = options.BaseUrl ?? DefaultBaseUrl;
        _baseUrl = new Uri(baseUrl.EndsWith("/", StringComparison.Ordinal) ? baseUrl : baseUrl + "/", UriKind.Absolute);
        _lang = string.IsNullOrEmpty(options.Lang) ? null : options.Lang;
        if (options.Timeout <= TimeSpan.Zero && options.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Timeout must be positive or Timeout.InfiniteTimeSpan");
        }
        _timeout = options.Timeout;
        _transport = options.Transport ?? new HttpClientTransport();

        RequestFn request = RequestAsync;
        Client = new ClientApi(request);
        Sale = new SaleApi(request);
        Orders = new OrdersApi(request, DownloadAsync);
        Account = new AccountApi(request);
    }

    /// <summary>Client API (<c>client/v1</c>): balance, tariffs, buying one proxy, managing proxies, rotation.</summary>
    public ClientApi Client { get; }

    /// <summary>Catalog and purchases (<c>v1/sale</c>, <c>v1/deferred-orders</c>).</summary>
    public SaleApi Sale { get; }

    /// <summary>Bought orders (<c>v1/orders</c>, <c>v1/proxy-recoveries</c>).</summary>
    public OrdersApi Orders { get; }

    /// <summary>Balances and configuration (<c>v1/user</c>, <c>v1/config</c>).</summary>
    public AccountApi Account { get; }

    private async Task<JsonElement> RequestAsync(string method, string path, Query? query, object? body, bool auth, CancellationToken cancellationToken)
    {
        var response = await SendAsync(method, path, query, body, auth, cancellationToken).ConfigureAwait(false);
        if (response.Status == 204) return default;
        var data = Parse(response);
        if (response.Status < 200 || response.Status >= 300) throw ToApiException(response, data);

        // Billing quirk: HTTP 200 {"error": "Payment not found!"} instead of an error status.
        if (data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String &&
            data.EnumerateObject().All(p => p.Name == "error" || p.Name == "message"))
        {
            throw new ApiException(response.Status, error.GetString()!, null, data);
        }
        return data;
    }

    private async Task<VpnConfig> DownloadAsync(string path, CancellationToken cancellationToken)
    {
        var response = await SendAsync("GET", path, null, null, true, cancellationToken).ConfigureAwait(false);
        if (response.Status < 200 || response.Status >= 300) throw ToApiException(response, Parse(response));
        var disposition = response.Headers.TryGetValue("Content-Disposition", out var d) ? d : "";
        var match = FilenamePattern.Match(disposition);
        var contentType = response.Headers.TryGetValue("Content-Type", out var t) ? t : "application/octet-stream";
        return new VpnConfig(contentType.Split(';')[0].Trim(), match.Success ? match.Groups[1].Value : null, response.Content);
    }

    private async Task<TransportResponse> SendAsync(string method, string path, Query? query, object? body, bool auth, CancellationToken cancellationToken)
    {
        var pairs = (query?.Pairs ?? Array.Empty<KeyValuePair<string, string>>()).ToList();
        if (_lang != null) pairs.Add(new KeyValuePair<string, string>("lang", _lang));
        var url = new UriBuilder(new Uri(_baseUrl, path))
        {
            Query = string.Join("&", pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value))),
        }.Uri;

        var headers = new Dictionary<string, string> { ["Accept"] = "application/json", ["User-Agent"] = UserAgent };
        if (auth && _apiKey != null) headers["Authorization"] = "Bearer " + _apiKey;
        string? json = null;
        if (body != null)
        {
            headers["Content-Type"] = "application/json";
            json = JsonSerializer.Serialize(body, body.GetType());
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            return await _transport.SendAsync(new TransportRequest(method, url, headers, json), timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException e) when (timeout.IsCancellationRequested)
        {
            var ms = ((long)_timeout.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
            throw new TransportException($"Request timed out after {ms} ms", null, "", e);
        }
        catch (Exception e) when (!(e is OnlineProxyException))
        {
            throw new TransportException("Network error: " + e.Message, null, "", e);
        }
    }

    private static JsonElement Parse(TransportResponse response)
    {
        var text = response.Body;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new TransportException($"HTTP {response.Status}: response is not JSON", response.Status, Excerpt(text));
        }
    }

    /// <summary>Non-2xx JSON answer → the exception of its status.</summary>
    private static ApiException ToApiException(TransportResponse response, JsonElement data)
    {
        var status = response.Status;
        var isObject = data.ValueKind == JsonValueKind.Object;
        var message = isObject && data.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String && m.GetString() != ""
            ? m.GetString()!
            : Reasons.TryGetValue(status, out var reason) ? reason : "HTTP " + status.ToString(CultureInfo.InvariantCulture);
        var errors = new Dictionary<string, IReadOnlyList<string>>();
        if (isObject && data.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in e.EnumerateObject())
            {
                errors[field.Name] = field.Value.ValueKind == JsonValueKind.Array
                    ? field.Value.EnumerateArray().Select(Text).ToList()
                    : new List<string> { Text(field.Value) };
            }
        }
        switch (status)
        {
            case 401:
            case 403:
                return new AuthException(status, message, errors, data);
            case 456:
                return new BannedException(status, message, errors, data);
            case 404:
                return new NotFoundException(status, message, errors, data);
            case 422:
                return new ValidationException(status, message, errors, data);
            case 429:
                int? retryAfter = response.Headers.TryGetValue("Retry-After", out var header) &&
                    int.TryParse(header.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
                return new RateLimitException(status, message, errors, data, retryAfter);
            default:
                return new ApiException(status, message, errors, data);
        }
    }

    private static string Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    internal static string Excerpt(string body) => body.Length <= BodyExcerpt ? body : body.Substring(0, BodyExcerpt);

    /// <summary>A path id: a positive integer, else <see cref="ArgumentOutOfRangeException"/> (never sent to the server).</summary>
    internal static long PathId(long id, string name) =>
        id >= 1 ? id : throw new ArgumentOutOfRangeException(name, id, "Expected a positive integer id");
}
