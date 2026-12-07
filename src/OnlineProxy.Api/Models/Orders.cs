using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OnlineProxy.Api;

/// <summary>An order (<c>OrderResource</c>): a bought proxy.</summary>
public class Order
{
    /// <summary>Order id.</summary>
    public long Id { get; init; }

    /// <summary>Proxy id.</summary>
    public long ProxyId { get; init; }

    /// <summary>User id.</summary>
    public long UserId { get; init; }

    /// <summary>Login.</summary>
    public string Login { get; init; } = "";

    /// <summary>Password.</summary>
    public string Password { get; init; } = "";

    /// <summary><c>http</c> or <c>socks5</c>.</summary>
    public string Protocol { get; init; } = "";

    /// <summary>Host.</summary>
    public string Host { get; init; } = "";

    /// <summary>Port.</summary>
    public int Port { get; init; }

    /// <summary><c>IPv4</c> or <c>IPv6</c>.</summary>
    public string IpVersion { get; init; } = "";

    /// <summary><c>true</c>: private, <c>false</c>: shared.</summary>
    public bool Private { get; init; }

    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string GeoCountry { get; init; } = "";

    /// <summary>Region.</summary>
    public string? GeoRegion { get; init; }

    /// <summary>City.</summary>
    public string? GeoCity { get; init; }

    /// <summary>Mobile operator.</summary>
    public string? GeoOperator { get; init; }

    /// <summary>Rotation token; <c>null</c> unless the order supports configurable IP rotation. Keep it secret.</summary>
    public string? RotateIpToken { get; init; }

    /// <summary>Automatic IP rotation, minutes (0–60); <c>0</c>: off.</summary>
    public int RotateIpFreq { get; init; }

    /// <summary>Last IP rotation, ISO-8601 UTC.</summary>
    public string? IpRotatedAt { get; init; }

    /// <summary>Server rotation within the city is supported.</summary>
    public bool CityRotation { get; init; }

    /// <summary>City rotation frequency, hours: 0, 2, 8, 12 or 24; <c>0</c>: off.</summary>
    public int RotateCityFreq { get; init; }

    /// <summary>Last city rotation, ISO-8601 UTC.</summary>
    public string? CityRotatedAt { get; init; }

    /// <summary>When the credentials changed, ISO-8601 UTC.</summary>
    public string? CredentialsChangedAt { get; init; }

    /// <summary>When the credential change was seen, ISO-8601 UTC.</summary>
    public string? CredentialsChangeSeenAt { get; init; }

    /// <summary>TCP-fingerprint profile; <c>null</c>: the provider default.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>USD.</summary>
    public string Price { get; init; } = "";

    /// <summary>Service fee, USD.</summary>
    public string Fee { get; init; } = "";

    /// <summary>Seller income, USD.</summary>
    public string Income { get; init; } = "";

    /// <summary>Paid with bonus balance, USD.</summary>
    public string? Bonus { get; init; }

    /// <summary>Auto-renewal period, days; <c>null</c>: off.</summary>
    public int? ProlongPeriod { get; init; }

    /// <summary><c>success</c>, <c>low_balance</c>, <c>missing</c>, <c>out_of_stock</c>, <c>failed</c>.</summary>
    public string? ProlongStatus { get; init; }

    /// <summary>The renewal order.</summary>
    public long? ProlongOrderId { get; init; }

    /// <summary>Days.</summary>
    public int Period { get; init; }

    /// <summary>The batch purchase it came from.</summary>
    public long? BatchOrderId { get; init; }

    /// <summary>End, ISO-8601 UTC.</summary>
    public string StopAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string? CreatedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? UpdatedAt { get; init; }
}

/// <summary>The proxy of a <see cref="BuyerOrder"/>.</summary>
public sealed class OrderProxy
{
    /// <summary>Proxy id.</summary>
    public long Id { get; init; }

    /// <summary>Host name.</summary>
    public string? Hostname { get; init; }
}

/// <summary>Cashback of an order.</summary>
public sealed class Cashback
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>Order id.</summary>
    public long OrderId { get; init; }

    /// <summary>Percent.</summary>
    public decimal? Percent { get; init; }

    /// <summary>USD.</summary>
    public string Refund { get; init; } = "";

    /// <summary>USD.</summary>
    public string WriteOff { get; init; } = "";

    /// <summary>User id.</summary>
    public long? UserId { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? CreatedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? UpdatedAt { get; init; }
}

/// <summary>A bonus balance transaction.</summary>
public sealed class BonusTransaction
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>Bonus balance id.</summary>
    public long BonusId { get; init; }

    /// <summary><c>credit</c> or <c>debit</c>.</summary>
    public string Type { get; init; } = "";

    /// <summary><c>order</c>.</summary>
    public string Kind { get; init; } = "";

    /// <summary>USD.</summary>
    public string Amount { get; init; } = "";

    /// <summary>USD.</summary>
    public string Before { get; init; } = "";

    /// <summary>USD.</summary>
    public string After { get; init; } = "";

    /// <summary>Order id.</summary>
    public long OrderId { get; init; }

    /// <summary><c>Y-m-d H:i:s</c> in UTC+3, not ISO-8601.</summary>
    public string CreatedAt { get; init; } = "";
}

/// <summary>An order of <see cref="OrdersApi.ListAsync"/>: <see cref="Order"/> plus loaded relations.</summary>
public sealed class BuyerOrder : Order
{
    /// <summary>The proxy.</summary>
    public OrderProxy Proxy { get; init; } = new OrderProxy();

    /// <summary>Cashback.</summary>
    public Cashback? Cashback { get; init; }

    /// <summary>Bonus debit.</summary>
    public BonusTransaction? DebitBonusTransaction { get; init; }

    /// <summary>Bonus credit.</summary>
    public BonusTransaction? CreditBonusTransaction { get; init; }
}

/// <summary>Links of a <see cref="Page{T}"/>.</summary>
public sealed class PageLinks
{
    /// <summary>First page URL.</summary>
    public string First { get; init; } = "";

    /// <summary>Last page URL.</summary>
    public string Last { get; init; } = "";

    /// <summary>Previous page URL.</summary>
    public string? Prev { get; init; }

    /// <summary>Next page URL; <c>null</c> on the last page.</summary>
    public string? Next { get; init; }
}

/// <summary>A link of <see cref="PageMeta.Links"/>.</summary>
public sealed class PageMetaLink
{
    /// <summary>URL.</summary>
    public string? Url { get; init; }

    /// <summary>Label.</summary>
    public string Label { get; init; } = "";

    /// <summary>Page number.</summary>
    public int? Page { get; init; }

    /// <summary>The current page.</summary>
    public bool Active { get; init; }
}

/// <summary>Paginator meta.</summary>
public sealed class PageMeta
{
    /// <summary>Current page, from 1.</summary>
    public int CurrentPage { get; init; }

    /// <summary>Index of the first item; <c>null</c> on an empty page.</summary>
    public int? From { get; init; }

    /// <summary>Last page.</summary>
    public int LastPage { get; init; }

    /// <summary>Page links.</summary>
    public IReadOnlyList<PageMetaLink> Links { get; init; } = new List<PageMetaLink>();

    /// <summary>Base URL.</summary>
    public string Path { get; init; } = "";

    /// <summary>Items per page.</summary>
    public int PerPage { get; init; }

    /// <summary>Index of the last item; <c>null</c> on an empty page.</summary>
    public int? To { get; init; }

    /// <summary>Items in total.</summary>
    public int Total { get; init; }
}

/// <summary>Laravel paginator.</summary>
public sealed class Page<T>
{
    /// <summary>Items of the page.</summary>
    public IReadOnlyList<T> Data { get; init; } = new List<T>();

    /// <summary>Links.</summary>
    public PageLinks Links { get; init; } = new PageLinks();

    /// <summary>Meta.</summary>
    public PageMeta Meta { get; init; } = new PageMeta();
}

/// <summary>Result of <see cref="OrdersApi.RotateAsync"/>.</summary>
public sealed class OrderRotation
{
    /// <summary>Seconds until the next rotation is allowed.</summary>
    public int RotateIpAvailableIn { get; init; }
}

/// <summary>Connection settings of an order.</summary>
public sealed class Credentials
{
    /// <summary><c>http</c> or <c>socks5</c>.</summary>
    public string Protocol { get; init; } = "";

    /// <summary>Host.</summary>
    public string Host { get; init; } = "";

    /// <summary>Port.</summary>
    public int Port { get; init; }

    /// <summary>Login.</summary>
    public string Login { get; init; } = "";

    /// <summary>Password.</summary>
    public string Password { get; init; } = "";
}

/// <summary>The IP seen through the proxy.</summary>
public sealed class ExternalIp
{
    /// <summary>IPv4 or IPv6.</summary>
    public string Ip { get; init; } = "";
}

/// <summary>A downloaded VPN configuration.</summary>
public sealed class VpnConfig
{
    /// <summary>Creates the value.</summary>
    public VpnConfig(string contentType, string? filename, byte[] bytes)
    {
        ContentType = contentType;
        Filename = filename;
        Bytes = bytes;
    }

    /// <summary><c>text/plain</c> (<c>.ovpn</c>) or <c>application/zip</c>.</summary>
    public string ContentType { get; }

    /// <summary>From <c>Content-Disposition</c>, e.g. <c>config.ovpn</c>; <c>null</c> when absent.</summary>
    public string? Filename { get; }

    /// <summary>The file.</summary>
    public byte[] Bytes { get; }
}

/// <summary>A changed attribute.</summary>
public sealed class Change<T>
{
    /// <summary>Old value.</summary>
    public T From { get; init; } = default!;

    /// <summary>New value: apply it.</summary>
    public T To { get; init; } = default!;
}

/// <summary>Attributes changed by a protocol change or a recovery; unchanged ones are <c>null</c>.</summary>
public sealed class ProxyChanges
{
    /// <summary>Protocol.</summary>
    public Change<string>? Protocol { get; init; }

    /// <summary>Login.</summary>
    public Change<string>? Login { get; init; }

    /// <summary>Password.</summary>
    public Change<string>? Password { get; init; }

    /// <summary>Host.</summary>
    public Change<string>? Host { get; init; }

    /// <summary>Port.</summary>
    public Change<int>? Port { get; init; }

    /// <summary>Proxy id.</summary>
    public Change<long>? ProxyId { get; init; }
}

/// <summary>A protocol change of an order.</summary>
public sealed class ProtocolChange
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>Order id.</summary>
    public long OrderId { get; init; }

    /// <summary>Changed attributes; apply the <see cref="Change{T}.To"/> values.</summary>
    [JsonConverter(typeof(EmptyArrayAsObjectConverter<ProxyChanges>))]
    public ProxyChanges Changes { get; init; } = new ProxyChanges();

    /// <summary>ISO-8601 UTC.</summary>
    public string CreatedAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string UpdatedAt { get; init; } = "";
}

/// <summary>A recovery of a non-working private proxy.</summary>
public sealed class ProxyRecovery
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>Order id.</summary>
    public long OrderId { get; init; }

    /// <summary>Replacing the equipment or the proxy is allowed.</summary>
    public bool ReplaceAllowed { get; init; }

    /// <summary><c>new</c>, <c>precheck</c>, <c>reboot</c>, <c>postcheck</c>, <c>replace</c>.</summary>
    public string State { get; init; } = "";

    /// <summary>Pre-check result.</summary>
    public bool? Precheck { get; init; }

    /// <summary><c>success</c>, <c>throttle</c>, <c>fail</c>.</summary>
    public string? Reboot { get; init; }

    /// <summary>Post-check result.</summary>
    public bool? Postcheck { get; init; }

    /// <summary><c>equipment</c>, <c>proxy</c>, <c>out_of_stock</c>.</summary>
    public string? Replace { get; init; }

    /// <summary><c>null</c> unless replaced; empty (every property <c>null</c>) when nothing changed.</summary>
    [JsonConverter(typeof(EmptyArrayAsObjectConverter<ProxyChanges>))]
    public ProxyChanges? ReplaceChanges { get; init; }

    /// <summary><c>success</c>, <c>fail</c>, <c>expired</c>; <c>null</c> while in progress.</summary>
    public string? Status { get; init; }

    /// <summary>Support ticket.</summary>
    public long? TicketId { get; init; }

    /// <summary>Seconds until the next recovery is allowed.</summary>
    public int AvailableIn { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? CreatedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? UpdatedAt { get; init; }
}

/// <summary>Feedback on an order.</summary>
public sealed class Feedback
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>Order id.</summary>
    public long OrderId { get; init; }

    /// <summary><c>true</c>: good, <c>false</c>: bad.</summary>
    public bool? Rating { get; init; }

    /// <summary>Review text.</summary>
    public string? Review { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string CreatedAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string UpdatedAt { get; init; } = "";
}
