---
title: Testing
description: Test your integration offline with MockOnlineProxy — no network, token or money.
navigation:
  order: 5
---

`MockOnlineProxy` is an in-process fake of the OnlineProxy API that ships with the package. It is an `ITransport` that answers like the real backend — same shapes, same statuses and messages, `Retry-After` on cooldowns — and keeps a balance, offers, orders and their rotation times. Your code talks to a normal `OnlineProxyClient`, so nothing in it changes for tests. It is deterministic: ids, logins, ports and rotation tokens come from a counter, and time stands still until you call `AdvanceClock`. It is thread-safe.

## Setup

```csharp
using OnlineProxy.Api;

var mock = new MockOnlineProxy(new MockOptions { Balance = "10.00" });
var client = mock.Client(); // an OnlineProxyClient wired to the mock
```

| `MockOptions` | Default | Description |
|---|---|---|
| `ApiKey` | `"mock-key"` | Token the mock accepts. `mock.Client()` uses it; `mock.Client(new OnlineProxyClientOptions { ApiKey = "x" })` tests a wrong one (401). |
| `Balance` | `"100.00"` | Starting balance, USD, a decimal string. |
| `Offers` | DE private and US shared, see below | What is on sale (`IReadOnlyList<MockOffer>`); replaces the defaults. |
| `Clock` | `2026-01-01T00:00:00Z` | Start of the mock clock (`DateTimeOffset?`); it moves only with `AdvanceClock`. |

`MockOffer`: `{ Country, Type, Operator, City, Region?, Protocol (list of "http" / "socks5"), Prices (period → "2.50"), Stock, CityRotation? }`. Defaults:

| Country | Type | Operator / City | Prices (1 / 7 / 30 days) | Stock | City rotation |
|---|---|---|---|---|---|
| `DE` | `private` | Vodafone / Berlin | `2.50` / `12.00` / `40.00` | 5 | yes |
| `US` | `shared` | Verizon / New York | `0.90` / `5.00` / `18.00` | 5 | no |

```csharp
using System.Collections.Generic;
using OnlineProxy.Api;

var mock = new MockOnlineProxy(new MockOptions
{
    Offers = new[]
    {
        new MockOffer { Country = "FR", Type = "shared", Operator = "Orange", City = "Paris", Prices = new Dictionary<int, string> { [7] = "4.00" }, Stock = 3 },
    },
    Clock = new DateTimeOffset(2030, 5, 1, 12, 0, 0, TimeSpan.Zero),
});
```

`mock.Client(options?)` takes the usual [client options](/#client-options); `Transport` is ignored. To build the client yourself, set `mock.Transport` as the transport; any `BaseUrl` works:

```csharp
using OnlineProxy.Api;

var mock = new MockOnlineProxy();
var client = new OnlineProxyClient(new OnlineProxyClientOptions { ApiKey = "mock-key", Transport = mock.Transport });
```

## A full example

Buy a proxy, rotate its IP, hit the 120-second cooldown, move the clock, rotate again. No sleeping: the cooldown follows the mock clock. xUnit here; any test framework works the same.

```csharp
using System;
using System.Threading.Tasks;
using OnlineProxy.Api;
using Xunit;

public class OnlineProxyTests
{
    [Fact]
    public async Task RotatesWaitsOutTheCooldownRotatesAgain()
    {
        var mock = new MockOnlineProxy(new MockOptions { Balance = "10.00" });
        var client = mock.Client();
        var germany = new OrderFilter { GeoCountry = new[] { "DE" } };

        var tariff = (await client.Client.TariffsAsync(germany))[0];
        var proxy = await client.Client.OrderAsync(tariff.Period, tariff.Price, germany);
        Assert.Equal("7.50", mock.Balance());

        await client.Client.RotateAsync(proxy.RotateIpUrl!);
        var error = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.RotateAsync(proxy.RotateIpUrl!));
        Assert.Equal(120, error.RetryAfter);

        mock.AdvanceClock(TimeSpan.FromSeconds(120));
        await client.Client.RotateAsync(proxy.RotateIpUrl!);
    }
}
```

## Errors

`FailNext(status, body?, path?)` makes the next request (or the next one to `path`, relative to `/api/`) answer that status. `body` is any JSON-serializable value, e.g. an anonymous object. Without a body it sends the server's default: `{"message": "Unauthenticated."}` for 401, `Too Many Attempts.` plus `Retry-After: 60` for 429, `Banned` for 456, `{message, errors: {}}` for 422. `FailNext(200, new { error = "WARNING_LOW_BALANCE" })` reproduces the billing answer the server sends with HTTP 200. `FailNextTransport(status = 502, path?)` makes the next request fail with a non-JSON body (`TransportException`).

```csharp
using System.Threading.Tasks;
using OnlineProxy.Api;
using Xunit;

public class ErrorTests
{
    [Fact]
    public async Task MapsServerFailuresToTypedExceptions()
    {
        var mock = new MockOnlineProxy();
        var client = mock.Client();

        mock.FailNext(456);
        await Assert.ThrowsAsync<BannedException>(() => client.Client.BalanceAsync());

        mock.FailNext(200, new { error = "WARNING_LOW_BALANCE" }, path: "v1/sale/order");
        var billing = await Assert.ThrowsAsync<ApiException>(() => client.Sale.OrderManyAsync(1, "2.50"));
        Assert.Equal((200, "WARNING_LOW_BALANCE"), (billing.Status, billing.Message));

        mock.FailNextTransport(503);
        await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync());

        Assert.Equal("100.00", (await client.Client.BalanceAsync()).Value); // one-shot
    }
}
```

The state produces the real errors too: 401 `Unauthenticated.` without a valid token, 404 `Order not found.` for an unknown id, 422 with `Errors` for invalid parameters, 400 `No proxies available to order` for a wrong price or no stock, `Low Balance` / `Insufficient funds.` when the balance is short, `Order is not on sale` / `Proxy expired.` for an expired order, 429 with `Retry-After` on the rotation cooldowns (token 120 s, order 60 s, city 180 s).

## Inspecting requests

`mock.Requests` lists every request received: `Method`, `Path` (relative to `/api/`), `Query` (decoded; every key maps to its values, so repeated `geo_country[]` keeps them all), `Body` (the JSON of a POST/PUT), `Headers` (case-insensitive names).

```csharp
using System.Threading.Tasks;
using OnlineProxy.Api;
using Xunit;

public class RequestTests
{
    [Fact]
    public async Task SendsFiltersWithBrackets()
    {
        var mock = new MockOnlineProxy();
        await mock.Client().Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "DE", "US" } });

        var request = Assert.Single(mock.Requests);
        Assert.Equal(("GET", "client/v1/tariffs"), (request.Method, request.Path));
        Assert.Equal(new[] { "DE", "US" }, request.Query["geo_country[]"]);
        Assert.Equal("Bearer mock-key", request.Headers["authorization"]);
    }
}
```

## Control API

| Member | Description |
|---|---|
| `Client(options?)` | A normal `OnlineProxyClient` wired to the mock. |
| `Transport` | The fake `ITransport` (the mock itself). |
| `SetBalance(amount)` / `Balance()` | Set / read the balance, a decimal string. |
| `AddOffer(offer)` | Put an offer on sale. |
| `SetStock(country, type, n)` | Set the stock of an offer; throws `InvalidOperationException` for an unknown one. |
| `AdvanceClock(by)` | Move time forward by a `TimeSpan`: cooldowns run down, orders expire. |
| `Expire(orderId)` | The order ends now. |
| `FailNext(status, body?, path?)` | The next request answers that status and body. |
| `FailNextTransport(status = 502, path?)` | The next request fails with a non-JSON body. |
| `Orders()` | Snapshots of the bought orders, for assertions. |
| `Requests` | Log of the requests received (a copy). |
| `Reset()` | Back to the constructor's state (balance, offers, clock). |

## What the mock does

- **Client API**: `FiltersAsync` lists the values of offers in stock (`geo_country` arrives as an object with numeric keys when there are more than two countries, as on the server — the client normalizes it); `TariffsAsync` gives the minimum price per period; `OrderAsync` takes the exact minimum price, charges the balance and lowers the stock; `ProxiesAsync` splits active and expired by the clock; `UpdateProxyAsync` validates the frequencies; fingerprints work on private proxies only.
- **Sale**: `CatalogAsync`, `CountriesAsync`, `PoolsAsync` and `OfferAsync` are derived from the offers; `OrderManyAsync` buys at an exact pool price; `BatchOrderAsync` buys all `count` at once or answers 400; showcase purchases (`proxyId`) are not modelled (422 `The proxy_id is invalid.`); subscriptions and deferred orders are stored (deferred ones stay `new`: nothing links them to a top-up).
- **Orders**: paginated 15 per page with `Links`/`Meta`; `ExternalIpAsync` is `192.0.2.<id mod 256>`; `VpnConfigAsync` is a `text/plain` `config.ovpn`; `ChangeProtocolAsync` switches protocol and port (at most twice); `RecoverAsync` succeeds at once; `FeedbackAsync` answers 201, then 200.
- **Account**: `PaymentAsync` amounts are numbers, bonus `null`; `CheckBalanceAsync` uses the money balance only; `PeriodsAsync` `[1, 7, 14, 30]`; `FeeAsync` 30 % / `0.30`.
- Not imitated: the global rate limits (60/120 per minute), bonuses, reboot intervals of recoveries, another account's resources (403).
