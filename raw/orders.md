# Orders

> Bought orders — list, settings, rotation, credentials, VPN config, protocol change, recovery, feedback — client.Orders.

An order is a bought proxy; its `Id` is the proxy `Id` of the [Client API](/client).

`Order`: `{ Id, ProxyId, UserId, Login, Password, Protocol, Host, Port, IpVersion, Private, GeoCountry, GeoRegion, GeoCity, GeoOperator, RotateIpToken, RotateIpFreq, IpRotatedAt, CityRotation, RotateCityFreq, CityRotatedAt, CredentialsChangedAt, CredentialsChangeSeenAt, Fingerprint, Price, Fee, Income, Bonus, ProlongPeriod, ProlongStatus, ProlongOrderId, Period, BatchOrderId, StopAt, CreatedAt, UpdatedAt }`. Money fields are decimal strings.

All methods can throw `AuthException` (401, or 403 for another account's order), `NotFoundException`, `BannedException`, `RateLimitException` and `TransportException`.

## ListAsync

Your orders, newest first, 15 per page.

```csharp
Task<Page<BuyerOrder>> ListAsync(string? from = null, string? to = null, int? page = null, CancellationToken cancellationToken = default)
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
        from
      </code>
      
      , <code>
        to
      </code>
    </td>
    
    <td>
      <code>
        string?
      </code>
    </td>
    
    <td>
      Creation time bounds, inclusive. Prefer ISO-8601 with an offset: a value without one is read as UTC+3.
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        page
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      From 1.
    </td>
  </tr>
</tbody>
</table>

`Page<T>`: `{ Data, Links: { First, Last, Prev, Next }, Meta: { CurrentPage, From, LastPage, Links, Path, PerPage, To, Total } }`. `BuyerOrder` is `Order` plus `Proxy`, `Cashback`, `DebitBonusTransaction`, `CreditBonusTransaction`.

```csharp
var page = await client.Orders.ListAsync(page: 1);
Console.WriteLine($"{page.Meta.Total} orders");
```

## UpdateAsync

Changes rotation intervals and auto-renewal; properties you do not set keep their values.

```csharp
Task<Order> UpdateAsync(long id, UpdateOrderParams changes, CancellationToken cancellationToken = default)
```

<table>
<thead>
  <tr>
    <th>
      <code>
        UpdateOrderParams
      </code>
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
        RotateIpFreq
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      Minutes, 0–60; <code>
        0
      </code>
      
       — off.
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        RotateCityFreq
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      Hours: 0, 2, 8, 12 or 24; <code>
        0
      </code>
      
       — off.
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        ProlongPeriod
      </code>
    </td>
    
    <td>
      <code>
        int?
      </code>
    </td>
    
    <td>
      Auto-renewal period, days. Setting it to <code>
        null
      </code>
      
       explicitly turns auto-renewal off; not setting it leaves it unchanged.
    </td>
  </tr>
</tbody>
</table>

```csharp
var order = await client.Orders.UpdateAsync(id, new UpdateOrderParams { ProlongPeriod = 30 });
await client.Orders.UpdateAsync(id, new UpdateOrderParams { ProlongPeriod = null }); // auto-renewal off
```

Errors: `ValidationException` (`The selected renewal period is not available.`, `Renewal is not available.`), `ApiException` 400 `Proxy expired.`.

## RotateAsync

Queues an IP rotation. Once per 60 s per order.

```csharp
Task<OrderRotation> RotateAsync(long id, CancellationToken cancellationToken = default)
```

```csharp
var rotation = await client.Orders.RotateAsync(id);
Console.WriteLine($"next rotation in {rotation.RotateIpAvailableIn} s");
```

Errors: `RateLimitException` (cooldown), `ApiException` 400 (no IP rotation, or not active).

## CredentialsAsync

Current connection settings of an active order. 10 requests per minute per user.

```csharp
Task<Credentials> CredentialsAsync(long id, CancellationToken cancellationToken = default)
```

`Credentials`: `{ Protocol, Host, Port, Login, Password }`.

```csharp
var credentials = await client.Orders.CredentialsAsync(id);
Console.WriteLine($"{credentials.Host}:{credentials.Port}");
```

Errors: `ApiException` 400 `Order is not on sale`.

## ExternalIpAsync

The IP address seen through the proxy. Can take about 10 s.

```csharp
Task<ExternalIp> ExternalIpAsync(long id, CancellationToken cancellationToken = default)
```

```csharp
var ip = (await client.Orders.ExternalIpAsync(id)).Ip;
```

Errors: `ApiException` 400 (not active, IP not determined).

## VpnConfigAsync

Downloads the OpenVPN configuration of an active order whose provider supports it.

```csharp
Task<VpnConfig> VpnConfigAsync(long id, CancellationToken cancellationToken = default)
```

`VpnConfig`: `{ ContentType, Filename, Bytes }`. `ContentType` is `text/plain` (a `config.ovpn`) or `application/zip`, depending on the provider; `Filename` is `null` without a `Content-Disposition` header.

```csharp
using System.IO;

var file = await client.Orders.VpnConfigAsync(id);
File.WriteAllBytes(file.Filename ?? "config.ovpn", file.Bytes);
```

Errors: `ApiException` 400 (not active, no VPN), `ApiException` 500 (invalid provider answer).

## ChangeProtocolAsync

Switches the proxy to another protocol (`http` or `socks5`), at most twice per order. Credentials or even the proxy may change: apply the `To` values.

```csharp
Task<ProtocolChange> ChangeProtocolAsync(long id, string protocol, CancellationToken cancellationToken = default)
```

`ProtocolChange`: `{ Id, OrderId, Changes: { Protocol, Login, Password, Host, Port, ProxyId }, CreatedAt, UpdatedAt }`, each change `{ From, To }` or `null` when unchanged.

```csharp
var change = await client.Orders.ChangeProtocolAsync(id, "socks5");
if (change.Changes.Port != null) Console.WriteLine($"new port {change.Changes.Port.To}");
```

Errors: `ApiException` 400 `Protocol change is not available.`, `RateLimitException` (a change in progress, `RetryAfter == null`), `ValidationException`.

## RecoverAsync

Queues a recovery of a non-working private proxy: health check, reboot, check again and, with `replaceAllowed`, a replacement.

```csharp
Task<ProxyRecovery> RecoverAsync(long id, bool replaceAllowed, CancellationToken cancellationToken = default)
```

`ProxyRecovery`: `{ Id, OrderId, ReplaceAllowed, State, Precheck, Reboot, Postcheck, Replace, ReplaceChanges, Status, TicketId, AvailableIn, CreatedAt, UpdatedAt }`. `Status` is `null` while in progress.

```csharp
var recovery = await client.Orders.RecoverAsync(id, replaceAllowed: false);
```

Errors: `ApiException` 400 `Recovery is not supported.` / `Order is not on sale`, `RateLimitException` (the previous recovery is not finished, or the reboot interval).

## RecoveryAsync

A recovery; poll it until `Status` is not `null`.

```csharp
Task<ProxyRecovery> RecoveryAsync(long recoveryId, CancellationToken cancellationToken = default)
```

```csharp
var status = (await client.Orders.RecoveryAsync(7)).Status;
```

Errors: `NotFoundException` `ProxyRecovery not found.`.

## FeedbackAsync

Creates the order feedback, or updates it; omitted fields keep their values.

```csharp
Task<Feedback> FeedbackAsync(long id, bool? rating = null, string? review = null, CancellationToken cancellationToken = default)
```

`Feedback`: `{ Id, OrderId, Rating, Review, CreatedAt, UpdatedAt }`. `review` is 4–255 characters.

```csharp
await client.Orders.FeedbackAsync(id, rating: true, review: "Stable and fast");
```

Errors: `ValidationException`.
