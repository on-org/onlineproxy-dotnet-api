using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>Catalog and purchases (<c>v1/sale</c>, <c>v1/deferred-orders</c>): <c>client.Sale</c>.</summary>
public sealed class SaleApi
{
    private readonly RequestFn _request;

    internal SaleApi(RequestFn request) => _request = request;

    /// <summary>Public price overview per country (no token needed).</summary>
    public async Task<IReadOnlyList<CatalogItem>> CatalogAsync(CancellationToken cancellationToken = default) =>
        Json.Read<List<CatalogItem>>(await _request("GET", "v1/sale/catalog", null, null, false, cancellationToken).ConfigureAwait(false));

    /// <summary>Country codes enabled for the catalog, sorted (no token needed). Not a list of countries in stock.</summary>
    public async Task<IReadOnlyList<string>> CountriesAsync(CancellationToken cancellationToken = default) =>
        Json.Data<List<string>>(await _request("GET", "v1/sale/countries", null, null, false, cancellationToken).ConfigureAwait(false));

    /// <summary>Sale pools: one item per period, country, type and price, with the stock at that price.</summary>
    /// <param name="filter">Filters.</param>
    /// <param name="period">Days: 1, 7, 14 or 30; <c>null</c>: every period.</param>
    /// <param name="cityRotation"><c>true</c>: only offers with city rotation.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<IReadOnlyList<Pool>> PoolsAsync(ProxyFilter? filter = null, int? period = null, bool? cityRotation = null, CancellationToken cancellationToken = default)
    {
        var query = new Query().Filter(filter?.Wire()).Add("period", period).Add("city_rotation", cityRotation);
        return Json.Data<List<Pool>>(await _request("GET", "v1/sale/pools", query, null, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>What <paramref name="count"/> (1–10) purchases of the pool (<see cref="OfferFilter.Type"/>, <paramref name="period"/>, <paramref name="price"/>) would get.</summary>
    public async Task<Offer> OfferAsync(OfferFilter filters, int period, string price, int count, CancellationToken cancellationToken = default)
    {
        var query = new Query().Filter(filters.Wire(), "filters").Add("filters[type]", filters.Type)
            .Add("period", period).Add("price", price).Add("count", count);
        return Json.Read<Offer>(await _request("GET", "v1/sale/offer", query, null, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Buys one proxy from the pool with this <paramref name="period"/> and <paramref name="price"/> (bonus balance first,
    /// then money). Showcase purchase: <paramref name="proxyId"/> with <paramref name="referrerShopId"/>.
    /// 400 <c>Insufficient funds.</c> / <c>No proxies available to order</c>. The name is kept for parity with the other SDKs.
    /// </summary>
    public async Task<Order> OrderManyAsync(int period, string price, OrderFilter? filters = null, long? proxyId = null, string? referrerShopId = null, CancellationToken cancellationToken = default) =>
        Json.Data<Order>(await _request("POST", "v1/sale/order", null, SaleBody(period, price, filters, proxyId, referrerShopId), true, cancellationToken).ConfigureAwait(false));

    /// <summary>Queues the purchase of <paramref name="count"/> (2–10) proxies from one pool; bought by a background job.</summary>
    public async Task<BatchOrder> BatchOrderAsync(int period, string price, int count, OrderFilter? filters = null, CancellationToken cancellationToken = default)
    {
        var body = new Body().Set("filters", filters?.Wire().Body()).Set("period", period).Set("price", price).Set("count", count);
        return Json.Data<BatchOrder>(await _request("POST", "v1/sale/batchOrder", null, body, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>E-mail notification once matching proxies are in stock. An identical open subscription is returned as is.</summary>
    /// <param name="email">Where to send it.</param>
    /// <param name="filters">Filters.</param>
    /// <param name="period">Days; <c>null</c>: any period.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<Subscription> SubscribeAsync(string email, OrderFilter? filters = null, int? period = null, CancellationToken cancellationToken = default)
    {
        var body = new Body().Set("filters", filters?.Wire().Body()).Set("period", period).Set("email", email);
        return Json.Data<Subscription>(await _request("POST", "v1/sale/order/subscriptions", null, body, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Your deferred orders (not paginated).</summary>
    /// <param name="status"><c>new</c>, <c>pending</c>, <c>success</c>, <c>missing</c>, <c>low_balance</c>, <c>failed</c> or <c>expired</c>.</param>
    /// <param name="recent"><c>true</c>: only those updated within the last 30 minutes.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<IReadOnlyList<DeferredOrder>> DeferredOrdersAsync(string? status = null, bool? recent = null, CancellationToken cancellationToken = default) =>
        Json.Data<List<DeferredOrder>>(await _request("GET", "v1/deferred-orders", new Query().Add("status", status).Add("recent", recent), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Saves a purchase to run after a balance top-up that references it. No debit now.</summary>
    public async Task<DeferredOrder> CreateDeferredOrderAsync(int period, string price, OrderFilter? filters = null, long? proxyId = null, string? referrerShopId = null, CancellationToken cancellationToken = default) =>
        Json.Data<DeferredOrder>(await _request("POST", "v1/deferred-orders", null, SaleBody(period, price, filters, proxyId, referrerShopId), true, cancellationToken).ConfigureAwait(false));

    private static Body SaleBody(int period, string price, OrderFilter? filters, long? proxyId, string? referrerShopId) =>
        new Body().Set("filters", filters?.Wire().Body()).Set("period", period).Set("price", price)
            .Set("proxy_id", proxyId).Set("referrer_shop_id", referrerShopId);
}
