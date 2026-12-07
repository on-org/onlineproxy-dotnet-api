# Account

> Money and bonus balances, purchase check, rental periods and the service fee — client.Account.

All methods can throw `AuthException`, `BannedException`, `RateLimitException` and `TransportException`.

## PaymentAsync

Money and bonus balances.

```csharp
Task<Balances> PaymentAsync(CancellationToken cancellationToken = default)
```

`Balances`: `{ Payment, Bonus }`. `Payment`: `{ Id, IdUser, Spent, IncomeUsd, IncomeNow, CreatedAt, UpdatedAt, Balance }` — the amounts are JSON **numbers** here, unlike everywhere else, and arrive as `decimal`. `Bonus`: `{ Id, UserId, Balance, CreatedAt, UpdatedAt }` with `Balance` a decimal string; `null` until the first bonus. For the money balance as a string use [`Client.BalanceAsync()`](/client#balanceasync).

```csharp
var balances = await client.Account.PaymentAsync();
Console.WriteLine($"{balances.Payment?.Balance} USD, bonus {balances.Bonus?.Balance ?? "0.00"}");
```

## CheckBalanceAsync

Whether the balances cover `count` proxies at `price` each, and how the payment would be split (bonus balance first).

```csharp
Task<BalanceCheck> CheckBalanceAsync(string price, int count, CancellationToken cancellationToken = default)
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
        price
      </code>
    </td>
    
    <td>
      <code>
        string
      </code>
    </td>
    
    <td>
      Price of one proxy, USD.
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

`BalanceCheck`: `{ Enough, Lack, BonusUsage, BonusLeft, BonusCredit, BalanceUsage, BalanceLeft }`, amounts as decimal strings.

```csharp
var check = await client.Account.CheckBalanceAsync("2.50", 3);
if (!check.Enough) Console.WriteLine($"top up {check.Lack} USD");
```

Errors: `ValidationException`, `ApiException` with `Status` 200 for a billing error (`Payment not found!`).

## PeriodsAsync

Rental periods in days. Deprecated by the server: prefer [`Sale.PoolsAsync()`](/sale#poolsasync).

```csharp
Task<IReadOnlyList<int>> PeriodsAsync(CancellationToken cancellationToken = default)
```

```csharp
var periods = await client.Account.PeriodsAsync(); // [1, 7, 14, 30]
```

## FeeAsync

The service fee included in catalog prices: `Percent` of the price, at least `Min`. Purchases below `Min` are refused.

```csharp
Task<Fee> FeeAsync(CancellationToken cancellationToken = default)
```

`Fee`: `{ Percent (decimal), Min (string) }`.

```csharp
var fee = await client.Account.FeeAsync();
Console.WriteLine($"{fee.Percent} %, at least {fee.Min} USD");
```
