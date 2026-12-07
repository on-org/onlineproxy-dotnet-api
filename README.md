# OnlineProxy.Api

[![NuGet](https://img.shields.io/nuget/v/OnlineProxy.Api.svg)](https://www.nuget.org/packages/OnlineProxy.Api)
[![CI](https://github.com/on-org/onlineproxy-dotnet-api/actions/workflows/ci.yml/badge.svg)](https://github.com/on-org/onlineproxy-dotnet-api/actions/workflows/ci.yml)

Typed async C# / .NET client for the [OnlineProxy](https://onlineproxy.io) API: buy mobile proxies, manage and rotate them.
`netstandard2.0` and `net8.0`: .NET Framework 4.6.2+, .NET 6/8/9+, Unity/Mono.

```bash
dotnet add package OnlineProxy.Api
```

```csharp
using OnlineProxy.Api;

var client = new OnlineProxyClient(Environment.GetEnvironmentVariable("ONLINEPROXY_KEY"));

var balance = await client.Client.BalanceAsync();
var germany = new OrderFilter { GeoCountry = new[] { "DE" } };
var tariff = (await client.Client.TariffsAsync(germany)).FirstOrDefault();
if (tariff != null)
{
    var proxy = await client.Client.OrderAsync(tariff.Period, tariff.Price, germany);
    Console.WriteLine($"balance {balance.Value} USD, proxy {proxy.Host}:{proxy.Port}");
    if (proxy.RotateIpUrl != null) await client.Client.RotateAsync(proxy.RotateIpUrl);
}
```

## Testing

`MockOnlineProxy` is a built-in offline fake of the API: test your integration without network, token or money.
More in the [testing guide](https://on-org.github.io/onlineproxy-dotnet-api/testing).

```csharp
using OnlineProxy.Api;

var mock = new MockOnlineProxy(new MockOptions { Balance = "10.00" });
var client = mock.Client();

var proxy = await client.Client.OrderAsync(1, "2.50", new OrderFilter { GeoCountry = new[] { "DE" } });
var url = proxy.RotateIpUrl ?? throw new Exception("no rotation URL");
await client.Client.RotateAsync(url);
try
{
    await client.Client.RotateAsync(url);
    throw new Exception("expected the 120 s cooldown");
}
catch (RateLimitException e) when (e.RetryAfter == 120) { }
mock.AdvanceClock(TimeSpan.FromSeconds(120));
await client.Client.RotateAsync(url);

if (mock.Balance() != "7.50") throw new Exception($"unexpected balance {mock.Balance()}");
Console.WriteLine($"proxy {proxy.Host}:{proxy.Port}, balance {mock.Balance()}");
```

Documentation: **https://on-org.github.io/onlineproxy-dotnet-api/** · Changes: [CHANGELOG.md](CHANGELOG.md) · License: Apache-2.0
