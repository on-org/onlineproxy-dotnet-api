# Client API

> Balance, tariffs, buying one proxy, managing and rotating proxies — client.Client.

The Client API (`https://onlineproxy.io/api/client/v1`) is the minimal integration: check prices, buy one proxy, manage it. A proxy here is the same object as an order in [`client.Orders`](/orders): `proxy.Id` works there too.

`ProxyFilter`: `{ GeoCountry, GeoRegion, GeoCity, GeoOperator, Type, Protocol }` — `IReadOnlyList<string>?` each, `null` or empty = any value. `Type` values: `private`, `shared`; `Protocol`: `http`, `socks5`.

`Proxy`: `{ Id, Login, Password, Protocol, Host, Port, GeoCountry, GeoCity, GeoOperator, Private, RotateIpUrl, RotateIpFreq, RotateIpFreqOptions, CityRotation, RotateCityFreq, StartAt, StopAt }`. `Login`/`Password`/`GeoCity`/`GeoOperator` may be `null`; `RotateIpUrl` is `null` when the IP cannot be rotated on demand.

All methods can throw `AuthException` (401), `BannedException` (456), `RateLimitException` (429, 60 requests per minute) and `TransportException`.

## BalanceAsync

Account balance in USD.

```csharp
Task<Balance> BalanceAsync(CancellationToken cancellationToken = default)
```

`Balance.Value` is a decimal string with 2 decimals, negative when below zero.

```csharp
var balance = await client.Client.BalanceAsync(); // balance.Value == "97.50"
```

## FiltersAsync

Filter values of the proxies available for purchase under the given filters.

```csharp
Task<AvailableFilters> FiltersAsync(ProxyFilter? filter = null, CancellationToken cancellationToken = default)
```

`AvailableFilters`: `{ GeoCountry: string?[], GeoRegion: string?[], GeoCity: FilterCity[] { GeoCity, GeoCountry }, GeoOperator: FilterOperator[] { GeoOperator, GeoCountry }, Type, Protocol }`. The server may send any list as an object with numeric keys (`{"0": "RU", "2": "BG"}`); the client always returns lists, in order.

```csharp
var filters = await client.Client.FiltersAsync(new ProxyFilter { GeoCountry = new[] { "DE" } });
foreach (var city in filters.GeoCity) Console.WriteLine(city.GeoCity);
```

Errors: `ValidationException` for malformed filters.

## TariffsAsync

Purchase periods under the filters with their current minimum price.

```csharp
Task<IReadOnlyList<Tariff>> TariffsAsync(ProxyFilter? filter = null, CancellationToken cancellationToken = default)
```

`Tariff`: `{ Period, Price }`. Empty when nothing is available. Pass `Period` and `Price` unchanged to `OrderAsync`.

```csharp
var tariffs = await client.Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "DE" }, Type = new[] { "private" } });
```

## OrderAsync

Buys one proxy and charges the balance. Not idempotent: each call buys a new proxy.

```csharp
Task<Proxy> OrderAsync(int period, string price, OrderFilter? filters = null, CancellationToken cancellationToken = default)
```

<table>
<thead>
  <tr>
    <th>
      Param
    </th>
    
    <th>
      Type
    </th>
    
    <th>
      Description
    </th>
  </tr>
</thead>

<tbody>
  <tr>
    <td>
      <code>
        period
      </code>
    </td>
    
    <td>
      <code>
        int
      </code>
    </td>
    
    <td>
      Days, a <code>
        Period
      </code>
      
       of <code>
        TariffsAsync()
      </code>
      
      .
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        price
      </code>
    </td>
    
    <td>
      <code>
        string
      </code>
    </td>
    
    <td>
      Must equal the current <code>
        Price
      </code>
      
       of that period for the same filters (higher too is refused).
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        filters
      </code>
    </td>
    
    <td>
      <code>
        OrderFilter?
      </code>
    </td>
    
    <td>
      <code>
        ProxyFilter
      </code>
      
       plus <code>
        bool? CityRotation
      </code>
      
       (<code>
        true
      </code>
      
       — only proxies with city rotation). Use the same filters as for <code>
        TariffsAsync
      </code>
      
      .
    </td>
  </tr>
</tbody>
</table>

```csharp
var proxy = await client.Client.OrderAsync(1, "2.50", new OrderFilter { GeoCountry = new[] { "DE" } });
```

Errors: `ApiException` 400 `No proxies available to order` (nothing matches, or the price is not the current one) or `Low Balance`; `ValidationException` (a missing period, an invalid price).

## ProxiesAsync

Your proxies, without pagination, in no guaranteed order.

```csharp
Task<IReadOnlyList<Proxy>> ProxiesAsync(bool? expired = null, CancellationToken cancellationToken = default)
```

Default: active proxies. `expired: true`: only finished ones (expired or refunded). Proxies of auto-renewal orders that have not started are in neither list.

```csharp
var active = await client.Client.ProxiesAsync();
var finished = await client.Client.ProxiesAsync(expired: true);
```

## ProxyAsync

One proxy, in any state.

```csharp
Task<Proxy> ProxyAsync(long id, CancellationToken cancellationToken = default)
```

```csharp
var proxy = await client.Client.ProxyAsync(id);
```

Errors: `NotFoundException`, `AuthException` 403 (another account's proxy).

## UpdateProxyAsync

Changes the automatic IP and city rotation frequency. `0` disables it; `null` leaves the value unchanged.

```csharp
Task<Proxy> UpdateProxyAsync(long id, int? rotateIpFreq = null, int? rotateCityFreq = null, CancellationToken cancellationToken = default)
```

<table>
<thead>
  <tr>
    <th>
      Param
    </th>
    
    <th>
      Type
    </th>
    
    <th>
      Description
    </th>
  </tr>
</thead>

<tbody>
  <tr>
    <td>
      <code>
        rotateIpFreq
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      Minutes, 0–60. Non-zero needs <code>
        RotateIpUrl
      </code>
      
      .
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        rotateCityFreq
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      Hours: 0, 2, 8, 12 or 24. Non-zero needs <code>
        CityRotation
      </code>
      
      .
    </td>
  </tr>
</tbody>
</table>

```csharp
var proxy = await client.Client.UpdateProxyAsync(id, rotateIpFreq: 5);
```

Errors: `ValidationException` (out of range, unsupported rotation), `ApiException` 400 `Proxy expired.`, `NotFoundException`.

## RotateCityAsync

Queues a change of the proxy server within the same city. Once per 180 s per proxy.

```csharp
Task RotateCityAsync(long id, CancellationToken cancellationToken = default)
```

```csharp
await client.Client.RotateCityAsync(id);
```

Errors: `RateLimitException` (cooldown; `RetryAfter` holds the seconds left), `ApiException` 400 (no city rotation, or not active).

## FingerprintProfilesAsync

TCP-fingerprint profiles a private proxy supports, and the current one.

```csharp
Task<FingerprintProfiles> FingerprintProfilesAsync(long id, CancellationToken cancellationToken = default)
```

`FingerprintProfiles`: `{ Profiles, Current }`; `Current` is `null` for the provider default.

```csharp
var fingerprints = await client.Client.FingerprintProfilesAsync(id);
Console.WriteLine($"{fingerprints.Current ?? "default"} of {string.Join(", ", fingerprints.Profiles)}");
```

Errors: `ApiException` 400 `Provider doesn't support fingerprint.` (shared proxy or provider without fingerprints).

## SetFingerprintAsync

Sets the TCP-fingerprint profile, or resets it to the provider default with `null`.

```csharp
Task SetFingerprintAsync(long id, string? value, CancellationToken cancellationToken = default)
```

```csharp
await client.Client.SetFingerprintAsync(id, "Windows 7");
await client.Client.SetFingerprintAsync(id, null);
```

Errors: `ValidationException` (`Invalid fingerprint value.`), `ApiException` 400 (not active, provider error).

## RotateAsync

Queues an IP rotation of the proxy. Once per 120 s per proxy. Authorized by the proxy's rotation token, not by the API token: no `Authorization` header is sent.

```csharp
Task RotateAsync(string tokenOrUrl, CancellationToken cancellationToken = default)
```

Pass the whole `RotateIpUrl` or its `token` value. Anyone with that URL can rotate the IP: keep it secret.

```csharp
var proxy = await client.Client.ProxyAsync(id);
if (proxy.RotateIpUrl != null) await client.Client.RotateAsync(proxy.RotateIpUrl);
```

Completion means the rotation is queued, not done. Errors: `RateLimitException` (cooldown), `ApiException` 400 `Proxy expired or doesn't exist.`, `ValidationException` (a missing or malformed token).
