using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>Balances and configuration (<c>v1/user</c>, <c>v1/config</c>): <c>client.Account</c>.</summary>
public sealed class AccountApi
{
    private readonly RequestFn _request;

    internal AccountApi(RequestFn request) => _request = request;

    /// <summary>Money and bonus balances. The money amounts are JSON numbers here.</summary>
    public async Task<Balances> PaymentAsync(CancellationToken cancellationToken = default) =>
        Json.Data<Balances>(await _request("GET", "v1/user/payment", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Whether the balances cover <paramref name="count"/> (1–10) proxies at <paramref name="price"/> each, and how the payment would be split.</summary>
    public async Task<BalanceCheck> CheckBalanceAsync(string price, int count, CancellationToken cancellationToken = default) =>
        Json.Data<BalanceCheck>(await _request("GET", "v1/user/payment/check-balance", new Query().Add("price", price).Add("count", count), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Rental periods, days (deprecated by the server; prefer <see cref="SaleApi.PoolsAsync"/>).</summary>
    public async Task<IReadOnlyList<int>> PeriodsAsync(CancellationToken cancellationToken = default) =>
        Json.Data<List<int>>(await _request("GET", "v1/config/periods", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Service fee included in catalog prices.</summary>
    public async Task<Fee> FeeAsync(CancellationToken cancellationToken = default) =>
        Json.Data<Fee>(await _request("GET", "v1/config/fee", null, null, true, cancellationToken).ConfigureAwait(false));
}
