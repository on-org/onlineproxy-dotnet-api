# Sale

> Catalog, pools, purchases, batch orders, stock subscriptions and deferred orders — client.Sale.

The sale part of the cabinet API (`https://onlineproxy.io/api/v1`). Prices are grouped into pools: one per period, country, type and price. Buy at a pool `Price` exactly.

`OrderFilter`: `ProxyFilter { GeoCountry, GeoRegion, GeoCity, GeoOperator, Type, Protocol }` (lists, empty = any) plus `bool? CityRotation`. The server echoes stored filters as `SaleFilters` (`{ GeoCountry, …, CityRotation }`, every list present).

All methods except `CatalogAsync` and `CountriesAsync` need a token and can throw `AuthException`, `BannedException`, `RateLimitException` (120 requests per minute) and `TransportException`.

## CatalogAsync

Public price overview per country. No token needed.

```csharp
Task<IReadOnlyList<CatalogItem>> CatalogAsync(CancellationToken cancellationToken = default)
```

`CatalogItem`: `{ Country, Types: [{ Type: "shared", Price }, { Type: "private", Price }], Periods: [{ Period: 1 | 7 | 30, Types }] }`. `Price` is `null` when not in stock.

```csharp
var catalog = await client.Sale.CatalogAsync();
```

## CountriesAsync

Country codes enabled for the catalog, sorted. No token needed. Not the list of countries in stock.

```csharp
Task<IReadOnlyList<string>> CountriesAsync(CancellationToken cancellationToken = default)
```

```csharp
var codes = await client.Sale.CountriesAsync(); // ["AD", "AE", …]
```

## PoolsAsync

Sale pools with the stock at each price.

```csharp
Task<IReadOnlyList<Pool>> PoolsAsync(ProxyFilter? filter = null, int? period = null, bool? cityRotation = null, CancellationToken cancellationToken = default)
```

`period`: 1, 7, 14 or 30. `Pool`: `{ Filters: { GeoCountry, Type }, Count, Price, Period }`.

```csharp
var pools = await client.Sale.PoolsAsync(new ProxyFilter { GeoCountry = new[] { "DE" } }, period: 7);
```

Errors: `ValidationException`.

## OfferAsync

What `count` purchases of a pool would get. Here the type is a single value.

```csharp
Task<Offer> OfferAsync(OfferFilter filters, int period, string price, int count, CancellationToken cancellationToken = default)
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
        filters
      </code>
    </td>
    
    <td>
      <code>
        OfferFilter
      </code>
    </td>
    
    <td>
      The <code>
        OrderFilter
      </code>
      
       lists and <code>
        CityRotation
      </code>
      
      , with a required single <code>
        Type
      </code>
      
      : <code>
        private
      </code>
      
       or <code>
        shared
      </code>
      
      .
    </td>
  </tr>
  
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
      Days: 1, 7, 14 or 30.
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
      A pool price.
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        count
      </code>
    </td>
    
    <td>
      <code>
        int
      </code>
    </td>
    
    <td>
      1–10.
    </td>
  </tr>
</tbody>
</table>

`Offer`: `{ GeoCity, GeoOperator, Rotate: { Configurable, Freq }?, Network ("3g" / "4g" / "5g"), Vpn, FingerprintSupported }`.

```csharp
var offer = await client.Sale.OfferAsync(new OfferFilter { Type = "shared", GeoCountry = new[] { "US" } }, 7, "5.00", 2);
```

Errors: `ApiException` 400 `No proxies available to order` (no pool at this price or not enough stock), `ValidationException`.

## OrderManyAsync

Buys one proxy from a pool and debits the balance (bonus balance first, up to 30 % of the price). Synchronous: returns the created [order](/orders).

```csharp
Task<Order> OrderManyAsync(int period, string price, OrderFilter? filters = null, long? proxyId = null, string? referrerShopId = null, CancellationToken cancellationToken = default)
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
      
      , <code>
        price
      </code>
    </td>
    
    <td>
      <code>
        int
      </code>
      
      , <code>
        string
      </code>
    </td>
    
    <td>
      The pool's period and exact price.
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
      Pool filters.
    </td>
  </tr>
  
  <tr>
    <td>
      <code>
        proxyId
      </code>
      
      , <code>
        referrerShopId
      </code>
    </td>
    
    <td>
      <code>
        long?
      </code>
      
      , <code>
        string?
      </code>
    </td>
    
    <td>
      Showcase purchase of a seller's proxy: both together.
    </td>
  </tr>
</tbody>
</table>

```csharp
var order = await client.Sale.OrderManyAsync(1, "2.50", new OrderFilter { GeoCountry = new[] { "DE" } });
```

Errors: `ApiException` 400 `Insufficient funds.` / `No proxies available to order`, `ApiException` with `Status` 200 for a billing error (`Payment not found!`), `ValidationException`.

## BatchOrderAsync

Queues the purchase of 2–10 proxies from one pool. A background job buys them; the created orders carry `BatchOrderId`.

```csharp
Task<BatchOrder> BatchOrderAsync(int period, string price, int count, OrderFilter? filters = null, CancellationToken cancellationToken = default)
```

`BatchOrder`: `{ Id, UserId, Filters, Period, Price, Count, Status, CreatedAt, UpdatedAt }`; `Status` is `new` in this answer.

```csharp
var batch = await client.Sale.BatchOrderAsync(7, "5.00", 3, new OrderFilter { GeoCountry = new[] { "US" } });
```

Errors: `ApiException` 400 `Insufficient funds.` / `No proxies available to order`, `ApiException` status 200 (billing), `ValidationException`.

## SubscribeAsync

E-mail notification once matching proxies are in stock.

```csharp
Task<Subscription> SubscribeAsync(string email, OrderFilter? filters = null, int? period = null, CancellationToken cancellationToken = default)
```

An identical open subscription is returned unchanged. `Subscription`: `{ Id, UserId, Email, Filters, Period, CheckAt, SatisfiedAt, CreatedAt, UpdatedAt }`.

```csharp
var subscription = await client.Sale.SubscribeAsync("me@example.com", new OrderFilter { GeoCountry = new[] { "FR" } });
```

Errors: `ApiException` 400 `Proxy in stock` (buy instead), `RateLimitException` with `RetryAfter == null` at 25 subscriptions, `ValidationException`.

## DeferredOrdersAsync

Your deferred orders, not paginated.

```csharp
Task<IReadOnlyList<DeferredOrder>> DeferredOrdersAsync(string? status = null, bool? recent = null, CancellationToken cancellationToken = default)
```

`recent: true` — only those updated within 30 minutes. `status`: `new`, `pending`, `success`, `missing`, `low_balance`, `failed`, `expired`.

```csharp
var pending = await client.Sale.DeferredOrdersAsync("pending");
```

## CreateDeferredOrderAsync

Saves a purchase to run after a balance top-up that references its id. No balance check, no debit now.

```csharp
Task<DeferredOrder> CreateDeferredOrderAsync(int period, string price, OrderFilter? filters = null, long? proxyId = null, string? referrerShopId = null, CancellationToken cancellationToken = default)
```

`DeferredOrder`: `{ Id, UserId, PaymentOrderId, ShopUserId, ProxyId, Filters, Period, Price, TestAllowReal, Status, OrderId, CreatedAt, UpdatedAt }`.

```csharp
var deferred = await client.Sale.CreateDeferredOrderAsync(30, "40.00", new OrderFilter { GeoCountry = new[] { "DE" } });
```

Errors: `ApiException` 400 `No proxies available to order` (no pool at this price), `ValidationException`.
