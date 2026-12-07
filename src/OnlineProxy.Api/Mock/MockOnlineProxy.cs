using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>
/// In-process fake OnlineProxy API for tests: no network, no token, no money. Time stands still unless
/// <see cref="AdvanceClock"/> moves it. It is an <see cref="ITransport"/> (<see cref="Transport"/>) that answers like
/// the real backend; <see cref="Client"/> returns a normal <see cref="OnlineProxyClient"/> wired to it. Control helpers
/// change stock, balance and time, queue failures and expose the state. Thread-safe.
/// <code>
/// var mock = new MockOnlineProxy(new MockOptions { Balance = "10.00" });
/// var client = mock.Client();
/// var tariff = (await client.Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "DE" } }))[0];
/// var proxy = await client.Client.OrderAsync(tariff.Period, tariff.Price, new OrderFilter { GeoCountry = new[] { "DE" } });
/// await client.Client.RotateAsync(proxy.RotateIpUrl!);
/// </code>
/// </summary>
public sealed class MockOnlineProxy : ITransport
{
    /// <summary>Base URL of clients made by <see cref="Client"/>. Never contacted: the mock answers in-process.</summary>
    public const string MockBaseUrl = "https://mock.onlineproxy.invalid/api/";

    private readonly object _gate = new object();
    private readonly MockState _state;

    /// <summary>Creates the mock; <c>null</c> means all defaults. Throws <see cref="ArgumentException"/> for a balance that is not a decimal string.</summary>
    public MockOnlineProxy(MockOptions? options = null)
    {
        _state = new MockState(options ?? new MockOptions());
    }

    /// <summary>The fake transport; set it as <see cref="OnlineProxyClientOptions.Transport"/> when you build the client yourself. Any base URL works.</summary>
    public ITransport Transport => this;

    /// <summary>Every request received, in order (a copy).</summary>
    public IReadOnlyList<MockRequest> Requests
    {
        get
        {
            lock (_gate) return _state.Requests.ToArray();
        }
    }

    /// <summary>
    /// A normal client wired to the mock. <see cref="OnlineProxyClientOptions.ApiKey"/> defaults to the mock's token
    /// (set another one, or <c>""</c> for none, to test a wrong token); <see cref="OnlineProxyClientOptions.Transport"/> is ignored.
    /// </summary>
    public OnlineProxyClient Client(OnlineProxyClientOptions? options = null)
    {
        var o = options?.Copy() ?? new OnlineProxyClientOptions();
        o.ApiKey ??= _state.ApiKey;
        o.BaseUrl ??= MockBaseUrl;
        o.Transport = this;
        return new OnlineProxyClient(o);
    }

    /// <summary>Set the balance, USD (<c>"5.00"</c>). Throws <see cref="ArgumentException"/> for anything but a decimal string with at most 2 decimals.</summary>
    public void SetBalance(string amount)
    {
        var cents = MockState.ToCents(amount) ?? throw new ArgumentException($"MockOnlineProxy: amount must be a decimal string, got {amount}", nameof(amount));
        lock (_gate) _state.Balance = cents;
    }

    /// <summary>The balance, USD, as <see cref="ClientApi.BalanceAsync"/> reports it.</summary>
    public string Balance()
    {
        lock (_gate) return MockState.FromCents(_state.Balance);
    }

    /// <summary>Put an offer on sale (a copy is stored).</summary>
    public void AddOffer(MockOffer offer)
    {
        lock (_gate) _state.Offers.Add(offer.Copy());
    }

    /// <summary>Set the stock of the offer of <paramref name="country"/> and <paramref name="type"/>. Throws <see cref="InvalidOperationException"/> when there is none.</summary>
    public void SetStock(string country, string type, int n)
    {
        lock (_gate)
        {
            var offer = _state.Offers.FirstOrDefault(o => o.Country == country && o.Type == type)
                ?? throw new InvalidOperationException($"MockOnlineProxy: no offer {country}/{type}");
            offer.Stock = n;
        }
    }

    /// <summary>Move the clock forward (whole seconds): cooldowns run down and orders expire.</summary>
    public void AdvanceClock(TimeSpan by)
    {
        if (by < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(by), "MockOnlineProxy: AdvanceClock needs a non-negative time");
        lock (_gate) _state.Now += (long)by.TotalSeconds;
    }

    /// <summary>The order ends now: it moves to <c>ProxiesAsync(expired: true)</c> and its operations answer 400. Throws <see cref="InvalidOperationException"/> for an unknown id.</summary>
    public void Expire(long orderId)
    {
        lock (_gate)
        {
            if (!_state.Orders.TryGetValue(orderId, out var order)) throw new InvalidOperationException($"MockOnlineProxy: no order {orderId}");
            order.StopSeconds = _state.Now;
        }
    }

    /// <summary>
    /// The next request (to <paramref name="path"/> only, relative to <c>/api/</c>, e.g. <c>client/v1/order</c>, when
    /// given) answers <paramref name="status"/> with <paramref name="body"/> (any value JSON-serializable, e.g. an
    /// anonymous object). Default bodies: <c>{"message": …}</c> per status, <c>{message, errors: {}}</c> for 422;
    /// 429 adds <c>Retry-After: 60</c>. <c>FailNext(200, new { error = "WARNING_LOW_BALANCE" })</c> reproduces the billing quirk.
    /// </summary>
    public void FailNext(int status, object? body = null, string? path = null)
    {
        var node = body == null ? null : body as JsonNode ?? JsonSerializer.SerializeToNode(body, body.GetType());
        lock (_gate) _state.Failures.Add(new Failure(path, status, node, false));
    }

    /// <summary>The next request (to <paramref name="path"/> only, when given) fails at transport level: a non-JSON body with HTTP <paramref name="status"/>.</summary>
    public void FailNextTransport(int status = 502, string? path = null)
    {
        lock (_gate) _state.Failures.Add(new Failure(path, status, null, true));
    }

    /// <summary>Bought orders, oldest first (snapshots).</summary>
    public IReadOnlyList<MockOrder> Orders()
    {
        lock (_gate) return _state.Orders.Values.Select(o => o.Snapshot()).ToArray();
    }

    /// <summary>Back to the constructor's state: balance, offers, clock; no orders, logs or failures.</summary>
    public void Reset()
    {
        lock (_gate) _state.Reset();
    }

    Task<TransportResponse> ITransport.SendAsync(TransportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) return Task.FromResult(Handle(request));
    }

    private TransportResponse Handle(TransportRequest request)
    {
        var absolute = request.Url.AbsolutePath;
        var at = absolute.IndexOf("/api/", StringComparison.Ordinal);
        var path = at < 0 ? absolute.TrimStart('/') : absolute.Substring(at + 5);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in request.Headers) headers[h.Key] = h.Value;
        var req = new MockRequest(request.Method.ToUpperInvariant(), path, ParseQuery(request.Url.Query), request.Body, headers);
        _state.Requests.Add(req);

        var failure = _state.TakeFailure(req.Path);
        if (failure != null)
        {
            if (failure.Transport) return Html(failure.Status, "Mock transport failure");
            var extra = failure.Status == 429 ? new Dictionary<string, string> { ["Retry-After"] = "60" } : null;
            return Respond(new Reply(failure.Status, failure.Body?.DeepClone() ?? MockHandlers.DefaultBody(failure.Status), null, extra));
        }

        var known = false;
        foreach (var route in MockHandlers.Routes)
        {
            var match = route.Pattern.Match(req.Path);
            if (!match.Success) continue;
            known = true;
            if (!route.Methods.Contains(req.Method)) continue;
            if (!route.Public && !(headers.TryGetValue("Authorization", out var auth) && auth == "Bearer " + _state.ApiKey))
            {
                return Respond(new Reply(401, new JsonObject { ["message"] = "Unauthenticated." }));
            }
            var id = match.Groups.Count > 1 ? long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            return Respond(route.Handler(_state, req, id));
        }
        return known
            ? Respond(new Reply(405, new JsonObject { ["message"] = "The method is not supported for this route." }))
            : Html(404, "Not Found");
    }

    private static Dictionary<string, IReadOnlyList<string>> ParseQuery(string query)
    {
        var result = new Dictionary<string, List<string>>();
        foreach (var pair in query.TrimStart('?').Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Decode(eq < 0 ? pair : pair.Substring(0, eq));
            if (!result.TryGetValue(key, out var values)) result[key] = values = new List<string>();
            values.Add(eq < 0 ? "" : Decode(pair.Substring(eq + 1)));
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value);
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    private static TransportResponse Respond(Reply reply)
    {
        if (reply.Status == 204) return new TransportResponse(204, Array.Empty<byte>(), reply.Headers);
        if (reply.Text != null) return new TransportResponse(reply.Status, reply.Text, reply.Headers);
        var headers = new Dictionary<string, string>(reply.Headers) { ["Content-Type"] = "application/json" };
        return new TransportResponse(reply.Status, reply.Json?.ToJsonString() ?? "null", headers);
    }

    private static TransportResponse Html(int status, string body) =>
        new TransportResponse(status, $"<html><body>{status} {body}</body></html>", new Dictionary<string, string> { ["Content-Type"] = "text/html" });
}
