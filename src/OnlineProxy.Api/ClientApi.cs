using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>Client API (<c>client/v1</c>): <c>client.Client</c>.</summary>
public sealed class ClientApi
{
    private readonly RequestFn _request;

    internal ClientApi(RequestFn request) => _request = request;

    /// <summary>Account balance in USD.</summary>
    public async Task<Balance> BalanceAsync(CancellationToken cancellationToken = default) =>
        Json.Read<Balance>(await _request("GET", "client/v1/balance", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Filter values of proxies available for purchase under <paramref name="filter"/>. Lists are normalized to lists.</summary>
    public async Task<AvailableFilters> FiltersAsync(ProxyFilter? filter = null, CancellationToken cancellationToken = default) =>
        Json.Read<AvailableFilters>(await _request("GET", "client/v1/filters", new Query().Filter(filter?.Wire()), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Periods available under <paramref name="filter"/> with their current minimum price. Empty when nothing is available.</summary>
    public async Task<IReadOnlyList<Tariff>> TariffsAsync(ProxyFilter? filter = null, CancellationToken cancellationToken = default) =>
        Json.Read<List<Tariff>>(await _request("GET", "client/v1/tariffs", new Query().Filter(filter?.Wire()), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Buys one proxy and charges the balance. <paramref name="price"/> must equal the current tariff price for
    /// <paramref name="period"/> and the same filters. Not idempotent. 400 (<see cref="ApiException"/>) when nothing
    /// matches, the price differs, or the balance is low.
    /// </summary>
    /// <param name="period">Days, a <see cref="Tariff.Period"/>.</param>
    /// <param name="price">USD, the <see cref="Tariff.Price"/> of that period.</param>
    /// <param name="filters">The same filters as for <see cref="TariffsAsync"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<Proxy> OrderAsync(int period, string price, OrderFilter? filters = null, CancellationToken cancellationToken = default)
    {
        var body = new Body().Set("filters", filters?.Wire().Body()).Set("period", period).Set("price", price);
        return Json.Read<Proxy>(await _request("POST", "client/v1/order", null, body, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Your active proxies, or with <paramref name="expired"/> <c>true</c> the finished ones. No pagination, no guaranteed order.</summary>
    public async Task<IReadOnlyList<Proxy>> ProxiesAsync(bool? expired = null, CancellationToken cancellationToken = default) =>
        Json.Read<List<Proxy>>(await _request("GET", "client/v1/proxies", new Query().Add("expired", expired), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>One proxy, in any state.</summary>
    public async Task<Proxy> ProxyAsync(long id, CancellationToken cancellationToken = default) =>
        Json.Read<Proxy>(await _request("GET", $"client/v1/proxies/{OnlineProxyClient.PathId(id, nameof(id))}", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Changes the automatic IP rotation (minutes, 0–60) and city rotation (hours: 0, 2, 8, 12, 24) frequency; <c>0</c> disables it. Returns the updated proxy.</summary>
    public async Task<Proxy> UpdateProxyAsync(long id, int? rotateIpFreq = null, int? rotateCityFreq = null, CancellationToken cancellationToken = default)
    {
        var body = new Body().Set("rotate_ip_freq", rotateIpFreq).Set("rotate_city_freq", rotateCityFreq);
        return Json.Read<Proxy>(await _request("PUT", $"client/v1/proxies/{OnlineProxyClient.PathId(id, nameof(id))}", null, body, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Queues a change of the proxy server within the city (once per 180 s per proxy).</summary>
    public async Task RotateCityAsync(long id, CancellationToken cancellationToken = default) =>
        await _request("POST", $"client/v1/proxies/{OnlineProxyClient.PathId(id, nameof(id))}/rotate-city", null, null, true, cancellationToken).ConfigureAwait(false);

    /// <summary>TCP-fingerprint profiles of a private proxy and the current one.</summary>
    public async Task<FingerprintProfiles> FingerprintProfilesAsync(long id, CancellationToken cancellationToken = default) =>
        Json.Read<FingerprintProfiles>(await _request("GET", $"client/v1/proxies/{OnlineProxyClient.PathId(id, nameof(id))}/fingerprint-profiles", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Sets the TCP-fingerprint profile (one of <see cref="FingerprintProfiles.Profiles"/>), or resets it with <c>null</c>.</summary>
    public async Task SetFingerprintAsync(long id, string? value, CancellationToken cancellationToken = default) =>
        await _request("PUT", $"client/v1/proxies/{OnlineProxyClient.PathId(id, nameof(id))}/fingerprint", null, new Body().Put("fingerprint", value), true, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Queues an IP rotation by the proxy's rotation token, once per 120 s per proxy. Pass the <c>token</c> of
    /// <see cref="Proxy.RotateIpUrl"/> or the whole URL. Sends no bearer token.
    /// </summary>
    public async Task RotateAsync(string tokenOrUrl, CancellationToken cancellationToken = default)
    {
        var token = tokenOrUrl;
        if (Uri.TryCreate(tokenOrUrl, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps))
        {
            token = "";
            foreach (var pair in url.Query.TrimStart('?').Split('&'))
            {
                if (pair.StartsWith("token=", StringComparison.Ordinal))
                {
                    token = Uri.UnescapeDataString(pair.Substring(6));
                    break;
                }
            }
        }
        await _request("GET", "client/v1/rotate", new Query().Add("token", token), null, false, cancellationToken).ConfigureAwait(false);
    }
}
