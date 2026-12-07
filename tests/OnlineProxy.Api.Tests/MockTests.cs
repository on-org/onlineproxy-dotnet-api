using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary>MockOnlineProxy through the real client: every operation, every control helper, errors and cooldowns.</summary>
public class MockTests
{
    private static readonly OrderFilter De = new OrderFilter { GeoCountry = new[] { "DE" } };
    private static readonly OrderFilter Us = new OrderFilter { GeoCountry = new[] { "US" } };

    /// <summary>A mock with one DE private proxy bought for a day.</summary>
    private static async Task<(MockOnlineProxy Mock, OnlineProxyClient Client, Proxy Proxy)> WithProxy(MockOptions? options = null)
    {
        var mock = new MockOnlineProxy(options);
        var client = mock.Client();
        var proxy = await client.Client.OrderAsync(1, "2.50", De);
        return (mock, client, proxy);
    }

    /// <summary>A raw request through the mock transport: the status and the JSON body as the backend would send it.</summary>
    private static async Task<(int Status, JsonNode? Body)> Raw(MockOnlineProxy mock, string method, string path, string? body = null)
    {
        var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer mock-key" };
        var res = await mock.Transport.SendAsync(new TransportRequest(method, new Uri("https://x.test/api/" + path), headers, body), CancellationToken.None);
        return (res.Status, res.Headers.TryGetValue("Content-Type", out var t) && t == "application/json" ? JsonNode.Parse(res.Body) : null);
    }

    private static TimeSpan Seconds(int n) => TimeSpan.FromSeconds(n);

    // ----- auth and transport -----

    [Fact]
    public async Task AMissingOrWrongTokenIs401Unauthenticated()
    {
        var mock = new MockOnlineProxy();
        foreach (var key in new[] { "nope", "" })
        {
            var e = await Assert.ThrowsAsync<AuthException>(() => mock.Client(new OnlineProxyClientOptions { ApiKey = key }).Client.BalanceAsync());
            Assert.Equal((401, "Unauthenticated."), (e.Status, e.Message));
        }
    }

    [Fact]
    public async Task RotateCatalogAndCountriesNeedNoToken()
    {
        var mock = new MockOnlineProxy();
        var anon = mock.Client(new OnlineProxyClientOptions { ApiKey = "" });
        Assert.Equal(2, (await anon.Sale.CatalogAsync()).Count);
        Assert.Equal(new[] { "DE", "US" }, await anon.Sale.CountriesAsync());
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => anon.Client.RotateAsync(new string('t', 64)))).Status);
        await Assert.ThrowsAsync<AuthException>(() => anon.Sale.PoolsAsync());
    }

    [Fact]
    public async Task WorksAsTheTransportOfAClientBuiltByHandWithAnyBaseUrlAndLogsRequests()
    {
        var mock = new MockOnlineProxy(new MockOptions { ApiKey = "k", Balance = "5.00" });
        var client = new OnlineProxyClient(new OnlineProxyClientOptions { ApiKey = "k", Lang = "de", Transport = mock.Transport });
        Assert.Equal("5.00", (await client.Client.BalanceAsync()).Value);
        await client.Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "DE" } });
        var requests = mock.Requests;
        Assert.Equal(new[] { ("GET", "client/v1/balance"), ("GET", "client/v1/tariffs") }, requests.Select(r => (r.Method, r.Path)));
        Assert.Equal(new[] { "lang" }, requests[0].Query.Keys);
        Assert.Equal(new[] { "DE" }, requests[1].Query["geo_country[]"]);
        Assert.Equal(("Bearer k", "application/json"), (requests[0].Headers["authorization"], requests[0].Headers["accept"]));
        Assert.Null(requests[0].Body);
    }

    [Fact]
    public async Task AnUnknownRouteIsANonJson404()
    {
        var mock = new MockOnlineProxy();
        var res = await mock.Transport.SendAsync(new TransportRequest("GET", new Uri("https://x.test/api/nope"), new Dictionary<string, string>(), null), CancellationToken.None);
        Assert.Equal(404, res.Status);
        Assert.StartsWith("<html>", res.Body, StringComparison.Ordinal);
        await Assert.ThrowsAsync<NotFoundException>(() => mock.Client().Orders.RecoveryAsync(1));
    }

    // ----- client API -----

    [Fact]
    public async Task FiltersAreValuesOfOffersInStockMoreThan2CountriesComeAsAnObjectAndAreNormalized()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();
        Fake.Same("""
            {
              "geo_country": ["DE", "US"],
              "geo_region": ["Land Berlin", "New York"],
              "geo_city": [{"geo_city": "Berlin", "geo_country": "DE"}, {"geo_city": "New York", "geo_country": "US"}],
              "geo_operator": [{"geo_operator": "Vodafone", "geo_country": "DE"}, {"geo_operator": "Verizon", "geo_country": "US"}],
              "type": ["private", "shared"],
              "protocol": ["http", "socks5"]
            }
            """, await client.Client.FiltersAsync());
        mock.AddOffer(new MockOffer { Country = "GB", Type = "shared", Operator = "EE", City = "London", Protocol = new[] { "http" }, Prices = new Dictionary<int, string> { [1] = "1.00" }, Stock = 1 });
        var raw = await Raw(mock, "GET", "client/v1/filters");
        Assert.Equal("""{"0":"DE","2":"US","4":"GB"}""", raw.Body!["geo_country"]!.ToJsonString());
        Assert.Equal(new[] { "DE", "US", "GB" }, (await client.Client.FiltersAsync()).GeoCountry);
        Assert.Equal(new[] { "US" }, (await client.Client.FiltersAsync(new ProxyFilter { Type = new[] { "shared" }, Protocol = new[] { "socks5" } })).GeoCountry);
        mock.SetStock("US", "shared", 0);
        Assert.Equal(new[] { "GB" }, (await client.Client.FiltersAsync(new ProxyFilter { Type = new[] { "shared" } })).GeoCountry);
    }

    [Fact]
    public async Task TariffsAreTheMinimumPricePerPeriodAmongMatchingOffers()
    {
        var client = new MockOnlineProxy().Client();
        Fake.Same("""[{"period":1,"price":"0.90"},{"period":7,"price":"5.00"},{"period":30,"price":"18.00"}]""", await client.Client.TariffsAsync());
        Fake.Same("""[{"period":1,"price":"2.50"},{"period":7,"price":"12.00"},{"period":30,"price":"40.00"}]""", await client.Client.TariffsAsync(De));
        Assert.Empty(await client.Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "FR" } }));
    }

    [Fact]
    public async Task OrderIs201ProxyStockMinus1BalanceMinusPriceDeterministicToken()
    {
        var (mock, client, proxy) = await WithProxy();
        Fake.Same($$"""
            {
              "id": 1, "login": "user1", "password": "pass1", "protocol": "http", "host": "proxy1.mock.invalid", "port": 10001,
              "geo_country": "DE", "geo_city": "Berlin", "geo_operator": "Vodafone", "private": true,
              "rotate_ip_url": "https://onlineproxy.io/api/client/v1/rotate?token=t{{new string('0', 62)}}1",
              "rotate_ip_freq": 0, "rotate_ip_freq_options": null, "city_rotation": true, "rotate_city_freq": 0,
              "start_at": "2026-01-01T00:00:00.000000Z", "stop_at": "2026-01-02T00:00:00.000000Z"
            }
            """, proxy);
        Assert.Equal("97.50", mock.Balance());
        Assert.Equal("97.50", (await client.Client.BalanceAsync()).Value);
        Assert.Single(mock.Orders());
        var socks = await client.Client.OrderAsync(7, "5.00", new OrderFilter { GeoCountry = new[] { "US" }, Protocol = new[] { "socks5" } });
        Assert.Equal(("socks5", false, false), (socks.Protocol, socks.Private, socks.CityRotation));
    }

    [Fact]
    public async Task OrderIs422ForAMissingOrInvalidPeriodAndPrice400ForAWrongPriceNoStockOrLowBalance()
    {
        var mock = new MockOnlineProxy(new MockOptions { Balance = "1.00" });
        var client = mock.Client();
        var invalid = await Assert.ThrowsAsync<ValidationException>(() => client.Client.OrderAsync(0, "1"));
        Assert.Equal(new[] { "The selected period is invalid." }, invalid.Errors["period"]);
        var (status, body) = await Raw(mock, "POST", "client/v1/order", "{}");
        Assert.Equal(422, status);
        Assert.Equal("The period field is required. (and 1 more error)", body!["message"]!.GetValue<string>());
        Assert.Equal(new[] { "period", "price" }, body["errors"]!.AsObject().Select(p => p.Key));
        var wrong = await Assert.ThrowsAsync<ApiException>(() => client.Client.OrderAsync(1, "2.40", De));
        Assert.Equal((400, "No proxies available to order"), (wrong.Status, wrong.Message));
        var low = await Assert.ThrowsAsync<ApiException>(() => client.Client.OrderAsync(1, "2.50", De));
        Assert.Equal((400, "Low Balance"), (low.Status, low.Message));
        mock.SetBalance("100.00");
        mock.SetStock("DE", "private", 0);
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Client.OrderAsync(1, "2.50", De))).Status);
    }

    [Fact]
    public async Task ProxiesProxyExpireAndAdvanceClockActiveVsFinished()
    {
        var (mock, client, proxy) = await WithProxy();
        Assert.Equal(new[] { proxy.Id }, (await client.Client.ProxiesAsync()).Select(p => p.Id));
        Assert.Empty(await client.Client.ProxiesAsync(expired: true));
        mock.AdvanceClock(TimeSpan.FromDays(1));
        Assert.Empty(await client.Client.ProxiesAsync());
        Assert.Equal(new[] { proxy.Id }, (await client.Client.ProxiesAsync(expired: true)).Select(p => p.Id));
        Assert.Equal(proxy.Id, (await client.Client.ProxyAsync(proxy.Id)).Id);
        Assert.Equal("Order not found.", (await Assert.ThrowsAsync<NotFoundException>(() => client.Client.ProxyAsync(99))).Message);

        var second = await client.Client.OrderAsync(1, "2.50", De);
        mock.Expire(second.Id);
        Assert.Empty(await client.Client.ProxiesAsync());
        Assert.Throws<InvalidOperationException>(() => mock.Expire(99));
    }

    [Fact]
    public async Task UpdateProxyChangesValues422Above60OrAnUnsupportedCityRotation400WhenExpired()
    {
        var (mock, client, proxy) = await WithProxy();
        var updated = await client.Client.UpdateProxyAsync(proxy.Id, rotateIpFreq: 5, rotateCityFreq: 2);
        Assert.Equal((5, 2), (updated.RotateIpFreq, updated.RotateCityFreq));
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Client.UpdateProxyAsync(proxy.Id, rotateIpFreq: 61));
        Assert.Equal(new[] { "The rotate ip freq must not be greater than 60." }, e.Errors["rotate_ip_freq"]);
        var shared = await client.Client.OrderAsync(1, "0.90", Us);
        await Assert.ThrowsAsync<ValidationException>(() => client.Client.UpdateProxyAsync(shared.Id, rotateCityFreq: 8));
        mock.Expire(proxy.Id);
        var expired = await Assert.ThrowsAsync<ApiException>(() => client.Client.UpdateProxyAsync(proxy.Id, rotateIpFreq: 0));
        Assert.Equal((400, "Proxy expired."), (expired.Status, expired.Message));
    }

    [Fact]
    public async Task RotateCityIs202AgainWithin180sIs429WithRetryAfterThenAllowedAfterAdvanceClock()
    {
        var (mock, client, proxy) = await WithProxy();
        await client.Client.RotateCityAsync(proxy.Id);
        mock.AdvanceClock(Seconds(30));
        var e = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.RotateCityAsync(proxy.Id));
        Assert.Equal(((int?)150, "Too many attempts. Try again in 150 seconds."), (e.RetryAfter, e.Message));
        mock.AdvanceClock(Seconds(150));
        await client.Client.RotateCityAsync(proxy.Id);
        var shared = await client.Client.OrderAsync(1, "0.90", Us);
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Client.RotateCityAsync(shared.Id))).Status);
    }

    [Fact]
    public async Task FingerprintProfilesSetResetWithNull422ForAnUnknownValue400ForASharedProxy()
    {
        var (_, client, proxy) = await WithProxy();
        var profiles = await client.Client.FingerprintProfilesAsync(proxy.Id);
        Assert.Null(profiles.Current);
        Assert.Contains("Linux", profiles.Profiles);
        await client.Client.SetFingerprintAsync(proxy.Id, "Linux");
        Assert.Equal("Linux", (await client.Client.FingerprintProfilesAsync(proxy.Id)).Current);
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Client.SetFingerprintAsync(proxy.Id, "BeOS"));
        Assert.Equal(new[] { "Invalid fingerprint value." }, e.Errors["fingerprint"]);
        await client.Client.SetFingerprintAsync(proxy.Id, null);
        Assert.Null((await client.Client.FingerprintProfilesAsync(proxy.Id)).Current);
        var shared = await client.Client.OrderAsync(1, "0.90", Us);
        var notSupported = await Assert.ThrowsAsync<ApiException>(() => client.Client.FingerprintProfilesAsync(shared.Id));
        Assert.Equal((400, "Provider doesn't support fingerprint."), (notSupported.Status, notSupported.Message));
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Client.SetFingerprintAsync(shared.Id, null))).Status);
        await Assert.ThrowsAsync<ValidationException>(() => client.Client.SetFingerprintAsync(shared.Id, "Linux"));
    }

    [Fact]
    public async Task RotateByTokenIs202429Within120s400UnknownOrExpired422Missing()
    {
        var (mock, client, proxy) = await WithProxy();
        var url = proxy.RotateIpUrl!;
        await client.Client.RotateAsync(url);
        Assert.False(mock.Requests.Last().Headers.ContainsKey("Authorization"));
        mock.AdvanceClock(Seconds(119));
        var e = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.RotateAsync(url));
        Assert.Equal(((int?)1, "Too many attempts. Try again in 1 seconds."), (e.RetryAfter, e.Message));
        mock.AdvanceClock(Seconds(1));
        await client.Client.RotateAsync(url);
        var unknown = await Assert.ThrowsAsync<ApiException>(() => client.Client.RotateAsync(new string('u', 64)));
        Assert.Equal((400, "Proxy expired or doesn't exist."), (unknown.Status, unknown.Message));
        var missing = await Assert.ThrowsAsync<ValidationException>(() => client.Client.RotateAsync(""));
        Assert.Equal(new[] { "The token field is required." }, missing.Errors["token"]);
        mock.Expire(proxy.Id);
        mock.AdvanceClock(Seconds(200));
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Client.RotateAsync(url))).Status);
    }

    // ----- sale -----

    [Fact]
    public async Task CatalogIsSharedThenPrivatePeriods1730NullWhenOutOfStock()
    {
        var catalog = await new MockOnlineProxy().Client().Sale.CatalogAsync();
        Fake.Same("""
            {
              "country": "DE",
              "types": [{"type": "shared", "price": null}, {"type": "private", "price": "2.50"}],
              "periods": [
                {"period": 1, "types": [{"type": "shared", "price": null}, {"type": "private", "price": "2.50"}]},
                {"period": 7, "types": [{"type": "shared", "price": null}, {"type": "private", "price": "12.00"}]},
                {"period": 30, "types": [{"type": "shared", "price": null}, {"type": "private", "price": "40.00"}]}
              ]
            }
            """, catalog[0]);
        Fake.Same("""[{"type":"shared","price":"0.90"},{"type":"private","price":null}]""", catalog[1].Types);
    }

    [Fact]
    public async Task PoolsHaveOneItemPerPeriodCountryTypeAndPriceWithTheStock()
    {
        var client = new MockOnlineProxy().Client();
        Fake.Same("""[{"filters":{"geo_country":"DE","type":"private"},"count":5,"price":"12.00","period":7}]""", await client.Sale.PoolsAsync(De, period: 7));
        Assert.Equal(6, (await client.Sale.PoolsAsync()).Count);
        Assert.Equal(3, (await client.Sale.PoolsAsync(cityRotation: true)).Count);
    }

    [Fact]
    public async Task OfferHasCharacteristics400WhenTheStockIsShort422ForABadCount()
    {
        var client = new MockOnlineProxy().Client();
        var privateType = new OfferFilter { Type = "private" };
        Fake.Same(
            """{"geo_city":["Berlin"],"geo_operator":["Vodafone"],"rotate":{"configurable":true,"freq":null},"network":["4g"],"vpn":false,"fingerprint_supported":true}""",
            await client.Sale.OfferAsync(privateType, 1, "2.50", 5));
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Sale.OfferAsync(privateType, 1, "2.50", 6))).Status);
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Sale.OfferAsync(privateType, 1, "2.50", 11));
        Assert.True(e.Errors.ContainsKey("count"));
    }

    [Fact]
    public async Task OrderManyBuysAtThePoolPrice400ForAnotherPriceOrLowFunds422ForAShowcaseProxy()
    {
        var mock = new MockOnlineProxy(new MockOptions { Balance = "3.00" });
        var client = mock.Client();
        var order = await client.Sale.OrderManyAsync(1, "2.50", De);
        Assert.Equal((1L, "2.50", "0.75", "1.75", "IPv4", "Land Berlin", (long?)null), (order.Id, order.Price, order.Fee, order.Income, order.IpVersion, order.GeoRegion, order.BatchOrderId));
        Assert.Equal("0.50", mock.Balance());
        Assert.Equal("No proxies available to order", (await Assert.ThrowsAsync<ApiException>(() => client.Sale.OrderManyAsync(1, "2.49"))).Message);
        Assert.Equal("Insufficient funds.", (await Assert.ThrowsAsync<ApiException>(() => client.Sale.OrderManyAsync(1, "2.50"))).Message);
        var showcase = await Assert.ThrowsAsync<ValidationException>(() => client.Sale.OrderManyAsync(1, "2.50", proxyId: 1, referrerShopId: "x"));
        Assert.Equal(new[] { "The proxy_id is invalid." }, showcase.Errors["proxy_id"]);
    }

    [Fact]
    public async Task BatchOrderIsAllOrNothingCreatedOrdersCarryBatchOrderId()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();
        var batch = await client.Sale.BatchOrderAsync(1, "0.90", 3, Us);
        Assert.Equal((1L, 3, "new", "0.90"), (batch.Id, batch.Count, batch.Status, batch.Price));
        Assert.Equal(new[] { "US" }, batch.Filters.GeoCountry);
        Assert.Equal((0, false), (batch.Filters.Type.Count, batch.Filters.CityRotation));
        Assert.Equal(new long?[] { 1, 1, 1 }, mock.Orders().Select(o => o.BatchOrderId));
        Assert.Equal("97.30", mock.Balance());
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Sale.BatchOrderAsync(1, "0.90", 3))).Status);
        Assert.Equal(3, mock.Orders().Count);
        Assert.Equal(new long?[] { 1, 1, 1 }, (await client.Orders.ListAsync()).Data.Select(o => o.BatchOrderId));
    }

    [Fact]
    public async Task SubscribeIs201AnIdenticalOne200400WhileInStock429At25()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();
        var inStock = await Assert.ThrowsAsync<ApiException>(() => client.Sale.SubscribeAsync("me@example.com", De));
        Assert.Equal((400, "Proxy in stock"), (inStock.Status, inStock.Message));
        mock.SetStock("DE", "private", 0);
        var sub = await client.Sale.SubscribeAsync("me@example.com", De, period: 7);
        Assert.Equal(("me@example.com", (int?)7, (string?)null), (sub.Email, sub.Period, sub.SatisfiedAt));
        Assert.Equal(new[] { "DE" }, sub.Filters.GeoCountry);
        Assert.Equal(Fake.Wire(sub), Fake.Wire(await client.Sale.SubscribeAsync("me@example.com", De, period: 7)));
        for (var i = 1; i < 25; i++) await client.Sale.SubscribeAsync($"u{i}@example.com", De);
        var limit = await Assert.ThrowsAsync<RateLimitException>(() => client.Sale.SubscribeAsync("last@example.com", De));
        Assert.Null(limit.RetryAfter);
        await Assert.ThrowsAsync<ValidationException>(() => client.Sale.SubscribeAsync("not-an-email"));
    }

    [Fact]
    public async Task DeferredOrdersCreateWithoutDebitListFilterByStatusAndRecent()
    {
        var mock = new MockOnlineProxy(new MockOptions { Balance = "0.00" });
        var client = mock.Client();
        var deferred = await client.Sale.CreateDeferredOrderAsync(1, "2.50", De);
        Assert.Equal(("new", "2.50", (long?)null), (deferred.Status, deferred.Price, deferred.OrderId));
        Assert.Equal(new[] { "DE" }, deferred.Filters.GeoCountry);
        Assert.Equal("0.00", mock.Balance());
        Assert.Equal(Fake.Wire(new[] { deferred }), Fake.Wire(await client.Sale.DeferredOrdersAsync()));
        Assert.Empty(await client.Sale.DeferredOrdersAsync("success"));
        mock.AdvanceClock(TimeSpan.FromMinutes(31));
        Assert.Empty(await client.Sale.DeferredOrdersAsync(recent: true));
        Assert.Equal(400, (await Assert.ThrowsAsync<ApiException>(() => client.Sale.CreateDeferredOrderAsync(1, "9.99"))).Status);
    }

    // ----- orders -----

    [Fact]
    public async Task ListIsNewestFirst15PerPageWithLinksAndMetaFromToFilter()
    {
        var mock = new MockOnlineProxy(new MockOptions
        {
            Balance = "1000.00",
            Offers = new[] { new MockOffer { Country = "DE", Type = "private", Operator = "O2", City = "Munich", Protocol = new[] { "http" }, Prices = new Dictionary<int, string> { [1] = "1.00" }, Stock = 20 } },
        });
        var client = mock.Client();
        for (var i = 0; i < 16; i++)
        {
            await client.Client.OrderAsync(1, "1.00");
            mock.AdvanceClock(Seconds(60));
        }
        var first = await client.Orders.ListAsync();
        Assert.Equal((15, 16L), (first.Data.Count, first.Data[0].Id));
        Assert.Equal((1, 2, (int?)1, (int?)15, 16, 15), (first.Meta.CurrentPage, first.Meta.LastPage, first.Meta.From, first.Meta.To, first.Meta.Total, first.Meta.PerPage));
        Assert.Equal("https://onlineproxy.io/api/v1/orders/buyer?page=2", first.Links.Next);
        Assert.Equal(new[] { 1L }, (await client.Orders.ListAsync(page: 2)).Data.Select(o => o.Id));
        var empty = await client.Orders.ListAsync(page: 3);
        Assert.Equal(((int?)null, (int?)null), (empty.Meta.From, empty.Meta.To));
        var window = await client.Orders.ListAsync("2026-01-01T00:01:00Z", "2026-01-01T00:02:00Z");
        Assert.Equal(new[] { 3L, 2L }, window.Data.Select(o => o.Id));
    }

    [Fact]
    public async Task UpdateSetsRotationAndProlongPeriod422ForAnUnavailablePeriod400WhenExpired()
    {
        var (mock, client, proxy) = await WithProxy();
        var order = await client.Orders.UpdateAsync(proxy.Id, new UpdateOrderParams { RotateIpFreq = 10, ProlongPeriod = 7 });
        Assert.Equal((10, (int?)7), (order.RotateIpFreq, order.ProlongPeriod));
        Assert.Null((await client.Orders.UpdateAsync(proxy.Id, new UpdateOrderParams { ProlongPeriod = null })).ProlongPeriod);
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Orders.UpdateAsync(proxy.Id, new UpdateOrderParams { ProlongPeriod = 14 }));
        Assert.Equal(new[] { "The selected renewal period is not available." }, e.Errors["prolong_period"]);
        mock.Expire(proxy.Id);
        var expired = await Assert.ThrowsAsync<ApiException>(() => client.Orders.UpdateAsync(proxy.Id, new UpdateOrderParams()));
        Assert.Equal((400, "Proxy expired."), (expired.Status, expired.Message));
    }

    [Fact]
    public async Task RotateIs202WithRotateIpAvailableIn429Within60sIpRotatedAtSet()
    {
        var (mock, client, proxy) = await WithProxy();
        Assert.Equal(60, (await client.Orders.RotateAsync(proxy.Id)).RotateIpAvailableIn);
        mock.AdvanceClock(Seconds(59));
        Assert.Equal((int?)1, (await Assert.ThrowsAsync<RateLimitException>(() => client.Orders.RotateAsync(proxy.Id))).RetryAfter);
        mock.AdvanceClock(Seconds(1));
        Assert.Equal(60, (await client.Orders.RotateAsync(proxy.Id)).RotateIpAvailableIn);
        Assert.Equal("2026-01-01T00:01:00.000000Z", (await client.Orders.ListAsync()).Data[0].IpRotatedAt);
    }

    [Fact]
    public async Task CredentialsExternalIpAndVpnConfig400OnceExpired()
    {
        var (mock, client, proxy) = await WithProxy();
        Fake.Same("""{"protocol":"http","host":"proxy1.mock.invalid","port":10001,"login":"user1","password":"pass1"}""", await client.Orders.CredentialsAsync(proxy.Id));
        Assert.Equal("192.0.2.1", (await client.Orders.ExternalIpAsync(proxy.Id)).Ip);
        var vpn = await client.Orders.VpnConfigAsync(proxy.Id);
        Assert.Equal(("text/plain", "config.ovpn"), (vpn.ContentType, vpn.Filename));
        Assert.Contains("remote proxy1.mock.invalid", Encoding.UTF8.GetString(vpn.Bytes));
        mock.Expire(proxy.Id);
        foreach (var call in new Func<Task>[]
        {
            () => client.Orders.CredentialsAsync(proxy.Id),
            () => client.Orders.ExternalIpAsync(proxy.Id),
            () => client.Orders.VpnConfigAsync(proxy.Id),
        })
        {
            var e = await Assert.ThrowsAsync<ApiException>(call);
            Assert.Equal((400, "Order is not on sale"), (e.Status, e.Message));
        }
        await Assert.ThrowsAsync<NotFoundException>(() => client.Orders.VpnConfigAsync(99));
    }

    [Fact]
    public async Task ChangeProtocolIs201WithChanges422ForTheSameProtocol400AfterTwoChanges()
    {
        var (_, client, proxy) = await WithProxy();
        var change = await client.Orders.ChangeProtocolAsync(proxy.Id, "socks5");
        Assert.Equal(proxy.Id, change.OrderId);
        Assert.Equal(("http", "socks5", 10001, 20001), (change.Changes.Protocol!.From, change.Changes.Protocol.To, change.Changes.Port!.From, change.Changes.Port.To));
        var credentials = await client.Orders.CredentialsAsync(proxy.Id);
        Assert.Equal(("socks5", 20001), (credentials.Protocol, credentials.Port));
        await Assert.ThrowsAsync<ValidationException>(() => client.Orders.ChangeProtocolAsync(proxy.Id, "socks5"));
        await client.Orders.ChangeProtocolAsync(proxy.Id, "http");
        var e = await Assert.ThrowsAsync<ApiException>(() => client.Orders.ChangeProtocolAsync(proxy.Id, "socks5"));
        Assert.Equal((400, "Protocol change is not available."), (e.Status, e.Message));
    }

    [Fact]
    public async Task RecoverAndRecoverySucceedAtOnce400ForASharedProxy404UnknownRecovery()
    {
        var (_, client, proxy) = await WithProxy();
        var recovery = await client.Orders.RecoverAsync(proxy.Id, replaceAllowed: true);
        Assert.Equal((proxy.Id, true, "success", 0), (recovery.OrderId, recovery.ReplaceAllowed, recovery.Status, recovery.AvailableIn));
        Assert.Equal(Fake.Wire(recovery), Fake.Wire(await client.Orders.RecoveryAsync(recovery.Id)));
        Assert.Equal("ProxyRecovery not found.", (await Assert.ThrowsAsync<NotFoundException>(() => client.Orders.RecoveryAsync(999))).Message);
        var shared = await client.Client.OrderAsync(1, "0.90", Us);
        var e = await Assert.ThrowsAsync<ApiException>(() => client.Orders.RecoverAsync(shared.Id, replaceAllowed: false));
        Assert.Equal((400, "Recovery is not supported."), (e.Status, e.Message));
    }

    [Fact]
    public async Task FeedbackIs201FirstThenAnUpdateKeepsOmittedFields422ForAShortReview()
    {
        var (mock, client, proxy) = await WithProxy();
        var created = await client.Orders.FeedbackAsync(proxy.Id, rating: true);
        Assert.Equal((proxy.Id, (bool?)true, (string?)null), (created.OrderId, created.Rating, created.Review));
        var updated = await client.Orders.FeedbackAsync(proxy.Id, review: "Works fine");
        Assert.Equal((created.Id, (bool?)true, "Works fine"), (updated.Id, updated.Rating, updated.Review));
        Assert.Equal(200, (await Raw(mock, "POST", $"v1/orders/{proxy.Id}/feedback", """{"rating":false}""")).Status);
        Assert.Equal(422, (await Assert.ThrowsAsync<ValidationException>(() => client.Orders.FeedbackAsync(proxy.Id, review: "no"))).Status);
    }

    // ----- account -----

    [Fact]
    public async Task PaymentCheckBalancePeriodsAndFee()
    {
        var (_, client, _) = await WithProxy();
        var balances = await client.Account.PaymentAsync();
        Assert.Equal((97.5m, 2.5m), (balances.Payment!.Balance, balances.Payment.Spent));
        Assert.Null(balances.Bonus);
        Fake.Same(
            """{"enough":false,"lack":"22.50","bonus_usage":"0.00","bonus_left":"0.00","bonus_credit":"0.00","balance_usage":"97.50","balance_left":"0.00"}""",
            await client.Account.CheckBalanceAsync("40.00", 3));
        var enough = await client.Account.CheckBalanceAsync("1.00", 2);
        Assert.Equal((true, "2.00", "95.50"), (enough.Enough, enough.BalanceUsage, enough.BalanceLeft));
        await Assert.ThrowsAsync<ValidationException>(() => client.Account.CheckBalanceAsync("1.00", 11));
        Assert.Equal(new[] { 1, 7, 14, 30 }, await client.Account.PeriodsAsync());
        Fake.Same("""{"percent":30,"min":"0.30"}""", await client.Account.FeeAsync());
    }

    // ----- control API -----

    [Fact]
    public async Task FailNextQueuesAStatusWithDefaultBodiesAPathFilter429RetryAfter60456AndTheBillingQuirk()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();
        mock.FailNext(401);
        Assert.Equal("Unauthenticated.", (await Assert.ThrowsAsync<AuthException>(() => client.Client.BalanceAsync())).Message);
        mock.FailNext(404);
        await Assert.ThrowsAsync<NotFoundException>(() => client.Client.BalanceAsync());
        mock.FailNext(422, new { message = "Bad.", errors = new { period = new[] { "Bad." } } });
        Assert.Equal(new[] { "Bad." }, (await Assert.ThrowsAsync<ValidationException>(() => client.Client.BalanceAsync())).Errors["period"]);
        mock.FailNext(429);
        var limit = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.BalanceAsync());
        Assert.Equal(((int?)60, "Too Many Attempts."), (limit.RetryAfter, limit.Message));
        mock.FailNext(456);
        await Assert.ThrowsAsync<BannedException>(() => client.Client.BalanceAsync());
        mock.FailNext(400, new { message = "Nope" });
        var nope = await Assert.ThrowsAsync<ApiException>(() => client.Client.BalanceAsync());
        Assert.Equal((400, "Nope"), (nope.Status, nope.Message));

        mock.FailNext(200, new { error = "WARNING_LOW_BALANCE" }, "v1/sale/order");
        Assert.Equal("100.00", (await client.Client.BalanceAsync()).Value);
        var billing = await Assert.ThrowsAsync<ApiException>(() => client.Sale.OrderManyAsync(1, "2.50"));
        Assert.Equal(typeof(ApiException), billing.GetType());
        Assert.Equal((200, "WARNING_LOW_BALANCE"), (billing.Status, billing.Message));
        Assert.Empty(mock.Orders());
    }

    [Fact]
    public async Task FailNextTransportIsANonJsonBodyOnce()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();
        mock.FailNextTransport();
        Assert.Equal((int?)502, (await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync())).Status);
        mock.FailNextTransport(503, "v1/config/fee");
        await client.Client.BalanceAsync();
        Assert.Equal((int?)503, (await Assert.ThrowsAsync<TransportException>(() => client.Account.FeeAsync())).Status);
        await client.Account.FeeAsync();
    }

    [Fact]
    public async Task SetBalanceBalanceAddOfferSetStockAndOptionsAreValidated()
    {
        var mock = new MockOnlineProxy();
        mock.SetBalance("0.50");
        Assert.Equal("0.50", mock.Balance());
        Assert.Throws<ArgumentException>(() => mock.SetBalance("1.234"));
        Assert.Throws<InvalidOperationException>(() => mock.SetStock("FR", "private", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => mock.AdvanceClock(Seconds(-1)));
        Assert.Throws<ArgumentException>(() => new MockOnlineProxy(new MockOptions { Balance = "x" }));
        mock.AddOffer(new MockOffer { Country = "FR", Type = "shared", Operator = "Orange", City = "Paris", Protocol = new[] { "http" }, Prices = new Dictionary<int, string> { [14] = "0.40" }, Stock = 1 });
        Fake.Same("""[{"period":14,"price":"0.40"}]""", await mock.Client().Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "FR" } }));
    }

    [Fact]
    public async Task TheClockOptionSetsTheStartResetRestoresBalanceOffersClockAndClearsOrdersAndLogs()
    {
        var mock = new MockOnlineProxy(new MockOptions { Clock = new DateTimeOffset(2030, 5, 1, 12, 0, 0, TimeSpan.Zero) });
        var client = mock.Client();
        var proxy = await client.Client.OrderAsync(7, "12.00", De);
        Assert.Equal(("2030-05-01T12:00:00.000000Z", "2030-05-08T12:00:00.000000Z"), (proxy.StartAt, proxy.StopAt));
        mock.AdvanceClock(Seconds(100));
        mock.FailNext(500);
        mock.Reset();
        Assert.Empty(mock.Orders());
        Assert.Empty(mock.Requests);
        Assert.Equal("100.00", mock.Balance());
        Assert.Equal("100.00", (await client.Client.BalanceAsync()).Value);
        var again = await client.Client.OrderAsync(7, "12.00", De);
        Assert.Equal((1L, "2030-05-01T12:00:00.000000Z"), (again.Id, again.StartAt));
    }

    [Fact]
    public async Task OrdersReturnsSnapshots()
    {
        var (mock, _, proxy) = await WithProxy();
        var copy = mock.Orders()[0];
        mock.Expire(proxy.Id);
        Assert.True(copy.StopAt > mock.Orders()[0].StopAt);
        Assert.Equal((proxy.Id, "2.50", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)), (copy.Id, copy.Price, copy.StartAt));
    }
}
