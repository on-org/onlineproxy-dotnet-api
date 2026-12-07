using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api;

/// <summary>Bought orders (<c>v1/orders</c>, <c>v1/proxy-recoveries</c>): <c>client.Orders</c>.</summary>
public sealed class OrdersApi
{
    private readonly RequestFn _request;
    private readonly DownloadFn _download;

    internal OrdersApi(RequestFn request, DownloadFn download)
    {
        _request = request;
        _download = download;
    }

    /// <summary>Your orders, newest first, 15 per page. The paginator is returned whole.</summary>
    /// <param name="from">Created at or after; prefer ISO-8601 with an offset (no offset = UTC+3).</param>
    /// <param name="to">Created at or before.</param>
    /// <param name="page">Page, from 1.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<Page<BuyerOrder>> ListAsync(string? from = null, string? to = null, int? page = null, CancellationToken cancellationToken = default) =>
        Json.Read<Page<BuyerOrder>>(await _request("GET", "v1/orders/buyer", new Query().Add("from", from).Add("to", to).Add("page", page), null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Changes rotation intervals and auto-renewal; properties left unset keep their values.</summary>
    public async Task<Order> UpdateAsync(long id, UpdateOrderParams changes, CancellationToken cancellationToken = default)
    {
        var body = new Body().Set("rotate_ip_freq", changes.RotateIpFreq).Set("rotate_city_freq", changes.RotateCityFreq);
        if (changes.ProlongPeriodSet) body.Put("prolong_period", changes.ProlongPeriod);
        return Json.Data<Order>(await _request("PUT", $"v1/orders/{Id(id)}", null, body, true, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Queues an IP rotation (once per 60 s per order). Returns the seconds until the next one is allowed.</summary>
    public async Task<OrderRotation> RotateAsync(long id, CancellationToken cancellationToken = default) =>
        Json.Read<OrderRotation>(await _request("POST", $"v1/orders/{Id(id)}/rotate", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Current connection settings of an active order (10 requests per minute per user).</summary>
    public async Task<Credentials> CredentialsAsync(long id, CancellationToken cancellationToken = default) =>
        Json.Data<Credentials>(await _request("GET", $"v1/orders/{Id(id)}/credentials", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>The IP address seen through the proxy (can take ~10 s).</summary>
    public async Task<ExternalIp> ExternalIpAsync(long id, CancellationToken cancellationToken = default) =>
        Json.Read<ExternalIp>(await _request("GET", $"v1/orders/{Id(id)}/external-ip", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Downloads the OpenVPN configuration: <c>.ovpn</c> (<c>text/plain</c>) or a zip, depending on the provider.</summary>
    public async Task<VpnConfig> VpnConfigAsync(long id, CancellationToken cancellationToken = default) =>
        await _download($"v1/orders/{Id(id)}/vpn-config", cancellationToken).ConfigureAwait(false);

    /// <summary>Switches the proxy to another protocol, <c>http</c> or <c>socks5</c> (at most twice per order). Apply the <see cref="Change{T}.To"/> values of <see cref="ProtocolChange.Changes"/>.</summary>
    public async Task<ProtocolChange> ChangeProtocolAsync(long id, string protocol, CancellationToken cancellationToken = default) =>
        Json.Data<ProtocolChange>(await _request("POST", $"v1/orders/{Id(id)}/protocol-change", null, new Body().Put("protocol", protocol), true, cancellationToken).ConfigureAwait(false));

    /// <summary>Queues a recovery of a non-working private proxy. Poll it with <see cref="RecoveryAsync"/>.</summary>
    /// <param name="id">Order id.</param>
    /// <param name="replaceAllowed">Allow replacing the equipment or the proxy (changes the credentials) when a reboot does not help.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<ProxyRecovery> RecoverAsync(long id, bool replaceAllowed, CancellationToken cancellationToken = default) =>
        Json.Data<ProxyRecovery>(await _request("POST", $"v1/orders/{Id(id)}/recover", null, new Body().Put("replace_allowed", replaceAllowed), true, cancellationToken).ConfigureAwait(false));

    /// <summary>A recovery; poll until <see cref="ProxyRecovery.Status"/> is not <c>null</c>.</summary>
    public async Task<ProxyRecovery> RecoveryAsync(long recoveryId, CancellationToken cancellationToken = default) =>
        Json.Data<ProxyRecovery>(await _request("GET", $"v1/proxy-recoveries/{OnlineProxyClient.PathId(recoveryId, nameof(recoveryId))}", null, null, true, cancellationToken).ConfigureAwait(false));

    /// <summary>Creates the order feedback, or updates it (arguments left <c>null</c> keep their values).</summary>
    /// <param name="id">Order id.</param>
    /// <param name="rating"><c>true</c>: good, <c>false</c>: bad.</param>
    /// <param name="review">4–255 characters.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<Feedback> FeedbackAsync(long id, bool? rating = null, string? review = null, CancellationToken cancellationToken = default) =>
        Json.Data<Feedback>(await _request("POST", $"v1/orders/{Id(id)}/feedback", null, new Body().Set("rating", rating).Set("review", review), true, cancellationToken).ConfigureAwait(false));

    private static long Id(long id) => OnlineProxyClient.PathId(id, nameof(id));
}
