---
title: OnlineProxy.Api
description: Typed async C# / .NET client for the OnlineProxy API — buy mobile proxies, manage and rotate them — with a built-in offline mock for tests.
---

## Install

One package for .NET Framework 4.6.2+, .NET 6/8/9+ and Unity/Mono (targets `netstandard2.0` and `net8.0`). The only dependency is `System.Text.Json`, and only on `netstandard2.0` (it is in-box on .NET 8+).

::code-group
```bash [dotnet CLI]
dotnet add package OnlineProxy.Api
```

```xml [PackageReference]
<PackageReference Include="OnlineProxy.Api" Version="1.0.0" />
```

```powershell [Package Manager]
Install-Package OnlineProxy.Api
```
::

## Quick start

Check the balance, pick a tariff, buy a proxy, rotate its IP.

```csharp
using OnlineProxy.Api;

var client = new OnlineProxyClient(Environment.GetEnvironmentVariable("ONLINEPROXY_KEY"));

var balance = await client.Client.BalanceAsync();
Console.WriteLine($"balance: {balance.Value} USD");

var filters = new OrderFilter { GeoCountry = new[] { "DE" }, Type = new[] { "private" } };
var tariff = (await client.Client.TariffsAsync(filters)).FirstOrDefault()
    ?? throw new InvalidOperationException("nothing on sale");

// The price must be the current tariff price; the balance is charged.
var proxy = await client.Client.OrderAsync(tariff.Period, tariff.Price, filters);
Console.WriteLine($"{proxy.Protocol}://{proxy.Login}:{proxy.Password}@{proxy.Host}:{proxy.Port}");

if (proxy.RotateIpUrl != null) await client.Client.RotateAsync(proxy.RotateIpUrl);
```

Every method is async (`Task<T>`) and takes an optional `CancellationToken` as its last parameter. The library awaits with `ConfigureAwait(false)`, so it is safe in UI and .NET Framework hosts with a synchronization context. `OnlineProxyClient` is thread-safe: create one and reuse it.

## Client options

```csharp
using OnlineProxy.Api;

var client = new OnlineProxyClient(new OnlineProxyClientOptions
{
    ApiKey = "your-token",
    Lang = "en",
    Timeout = TimeSpan.FromSeconds(15),
});
```

| Option | Type | Default | Description |
|---|---|---|---|
| `ApiKey` | `string?` | — | API token (`<id>\|<secret>`), sent as `Authorization: Bearer <ApiKey>`, never in the URL. Not needed for `Client.RotateAsync`, `Sale.CatalogAsync`, `Sale.CountriesAsync`. |
| `BaseUrl` | `string?` | `https://onlineproxy.io/api/` | API root; the client appends `client/v1/…` or `v1/…`. Trailing slash optional. |
| `Lang` | `string?` | — | Language of server messages (`lang` query parameter), e.g. `en`, `ru`. Unset: the account language. |
| `Timeout` | `TimeSpan` | 30 s | Per-request timeout; `Timeout.InfiniteTimeSpan` disables it. |
| `Transport` | `ITransport?` | `HttpClientTransport` | Transport: your own `HttpClient` (proxy, custom TLS, `IHttpClientFactory`), or a fake in tests. |

Every request sends `Accept: application/json` and `User-Agent: onlineproxy-dotnet-api/<version>`. `new OnlineProxyClient(apiKey)` is a shortcut for the defaults with a token. To use your own `HttpClient`:

```csharp
using System.Net;
using System.Net.Http;
using OnlineProxy.Api;

var http = new HttpClient(new HttpClientHandler { Proxy = new WebProxy("http://127.0.0.1:8080") });
var client = new OnlineProxyClient(new OnlineProxyClientOptions
{
    ApiKey = "your-token",
    Transport = new HttpClientTransport(http),
});
```

Sections: [`client.Client`](/client) (Client API: buy one proxy, manage, rotate), [`client.Sale`](/sale) (catalog, pools, batch and deferred purchases), [`client.Orders`](/orders) (bought orders), [`client.Account`](/account) (balances, config). Offline testing: [MockOnlineProxy](/testing).

Returned models keep the server's field names in PascalCase (`rotate_ip_url` → `RotateIpUrl`) and its types: money is a decimal `string` (`"2.50"`) — never a float — except the `Account.PaymentAsync()` amounts and `Account.FeeAsync().Percent`, which the server sends as numbers and arrive as `decimal`; dates are ISO-8601 strings. The `{ data: … }` wrapper of the `v1` API is removed, except for the paginated `Orders.ListAsync()`. The lists of `Client.FiltersAsync()` are always lists (the server may send objects with numeric keys). The balance model's field is `Balance.Value` (a member cannot share its type's name).

Filters are `ProxyFilter { GeoCountry, GeoRegion, GeoCity, GeoOperator, Type, Protocol }` (lists, `null` or empty = any); `OrderFilter` adds `bool? CityRotation` for purchases.

## Error handling

Every exception derives from `OnlineProxyException`. Branch on the class or `Status`, never on `Message`: it is localized.

| Class | When | Properties |
|---|---|---|
| `ApiException` | Any error answer: 400 business refusals, 500, and HTTP 200 `{"error": "…"}` (billing errors of `Sale.OrderManyAsync`, `Sale.BatchOrderAsync`, `Account.CheckBalanceAsync`). | `Status`, `Message`, `Errors`, `Body` |
| `AuthException` | 401 (missing or wrong token, API access disabled, IP not allowed) or 403 (another account's resource). Derives from `ApiException`. | as `ApiException` |
| `BannedException` | 456: the account is banned. Derives from `ApiException`. | as `ApiException` |
| `NotFoundException` | 404: unknown id. Derives from `ApiException`. | as `ApiException` |
| `ValidationException` | 422; `Errors` maps a field path (`filters.type`) to messages. Derives from `ApiException`. | as `ApiException` |
| `RateLimitException` | 429: rate limit (60/min Client API, 120/min `v1`) or a per-proxy cooldown. Derives from `ApiException`. | `RetryAfter` (seconds, `null` without `Retry-After`) |
| `TransportException` | Network error, request timeout, or a body that is not JSON. | `Status` (`null` without a response), `Body` (first 500 chars) |

Cancelling your own `CancellationToken` throws the usual `OperationCanceledException`, not an SDK exception.

```csharp
using OnlineProxy.Api;

try
{
    await client.Orders.RotateAsync(3122);
}
catch (RateLimitException e)
{
    Console.WriteLine($"retry in {e.RetryAfter ?? 60} s");
}
catch (ValidationException e)
{
    foreach (var error in e.Errors) Console.WriteLine($"{error.Key}: {string.Join("; ", error.Value)}");
}
catch (TransportException e)
{
    Console.Error.WriteLine($"network: {e.Status} {e.Body}");
}
```
