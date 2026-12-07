using System.Collections.Generic;

namespace OnlineProxy.Api;

/// <summary>Price of one proxy type in the catalog.</summary>
public sealed class CatalogTypePrice
{
    /// <summary><c>shared</c> or <c>private</c>.</summary>
    public string Type { get; init; } = "";

    /// <summary>USD; <c>null</c>: not in stock.</summary>
    public string? Price { get; init; }
}

/// <summary>Prices of one period in the catalog.</summary>
public sealed class CatalogPeriod
{
    /// <summary>Days: 1, 7 or 30.</summary>
    public int Period { get; init; }

    /// <summary><c>shared</c>, then <c>private</c>.</summary>
    public IReadOnlyList<CatalogTypePrice> Types { get; init; } = new List<CatalogTypePrice>();
}

/// <summary>Public price overview of one country.</summary>
public sealed class CatalogItem
{
    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string Country { get; init; } = "";

    /// <summary>Minimum over the periods: <c>shared</c>, then <c>private</c>.</summary>
    public IReadOnlyList<CatalogTypePrice> Types { get; init; } = new List<CatalogTypePrice>();

    /// <summary>Periods 1, 7, 30 in this order.</summary>
    public IReadOnlyList<CatalogPeriod> Periods { get; init; } = new List<CatalogPeriod>();
}

/// <summary>Country and type of a <see cref="Pool"/>.</summary>
public sealed class PoolFilters
{
    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string GeoCountry { get; init; } = "";

    /// <summary><c>private</c> or <c>shared</c>.</summary>
    public string Type { get; init; } = "";
}

/// <summary>A sale pool: one period, country, type and price, with the stock at that price.</summary>
public sealed class Pool
{
    /// <summary>Country and type.</summary>
    public PoolFilters Filters { get; init; } = new PoolFilters();

    /// <summary>Proxies available at this price.</summary>
    public int Count { get; init; }

    /// <summary>USD: pass it unchanged to <see cref="SaleApi.OrderManyAsync"/> / <see cref="SaleApi.BatchOrderAsync"/>.</summary>
    public string Price { get; init; } = "";

    /// <summary>Days: 1, 7, 14 or 30.</summary>
    public int Period { get; init; }
}

/// <summary>IP rotation of an <see cref="Offer"/>.</summary>
public sealed class OfferRotate
{
    /// <summary>The interval is configurable.</summary>
    public bool Configurable { get; init; }

    /// <summary>Fixed intervals, minutes; <c>null</c> when configurable.</summary>
    public IReadOnlyList<int>? Freq { get; init; }
}

/// <summary>What a purchase from a pool would get.</summary>
public sealed class Offer
{
    /// <summary>Cities.</summary>
    public IReadOnlyList<string> GeoCity { get; init; } = new List<string>();

    /// <summary>Operators.</summary>
    public IReadOnlyList<string> GeoOperator { get; init; } = new List<string>();

    /// <summary>IP rotation; <c>null</c> when unknown.</summary>
    public OfferRotate? Rotate { get; init; }

    /// <summary><c>3g</c>, <c>4g</c>, <c>5g</c>.</summary>
    public IReadOnlyList<string> Network { get; init; } = new List<string>();

    /// <summary>A VPN configuration is available.</summary>
    public bool Vpn { get; init; }

    /// <summary>TCP-fingerprint profiles are supported.</summary>
    public bool FingerprintSupported { get; init; }
}

/// <summary>Filters as the server stores them: every key present, an empty list = any.</summary>
public sealed class SaleFilters
{
    /// <summary>Countries.</summary>
    public IReadOnlyList<string> GeoCountry { get; init; } = new List<string>();

    /// <summary>Regions.</summary>
    public IReadOnlyList<string> GeoRegion { get; init; } = new List<string>();

    /// <summary>Cities.</summary>
    public IReadOnlyList<string> GeoCity { get; init; } = new List<string>();

    /// <summary>Operators.</summary>
    public IReadOnlyList<string> GeoOperator { get; init; } = new List<string>();

    /// <summary>Types.</summary>
    public IReadOnlyList<string> Type { get; init; } = new List<string>();

    /// <summary>Protocols.</summary>
    public IReadOnlyList<string> Protocol { get; init; } = new List<string>();

    /// <summary>Only proxies with city rotation.</summary>
    public bool CityRotation { get; init; }
}

/// <summary>A queued batch purchase.</summary>
public sealed class BatchOrder
{
    /// <summary>Batch id; its orders carry it as <see cref="Order.BatchOrderId"/>.</summary>
    public long Id { get; init; }

    /// <summary>User id.</summary>
    public long UserId { get; init; }

    /// <summary>Filters.</summary>
    public SaleFilters Filters { get; init; } = new SaleFilters();

    /// <summary>Days.</summary>
    public int Period { get; init; }

    /// <summary>USD per proxy.</summary>
    public string Price { get; init; } = "";

    /// <summary>Proxies to buy, 2–10.</summary>
    public int Count { get; init; }

    /// <summary><c>new</c>, <c>in_progress</c>, <c>success</c>, <c>low_balance</c>, <c>out_of_stock</c>, <c>failed</c>, <c>expired</c>, <c>timeout</c>; always <c>new</c> when created.</summary>
    public string Status { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string CreatedAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string UpdatedAt { get; init; } = "";
}

/// <summary>An e-mail notification once matching proxies are in stock.</summary>
public sealed class Subscription
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>User id.</summary>
    public long UserId { get; init; }

    /// <summary>E-mail.</summary>
    public string Email { get; init; } = "";

    /// <summary>Filters.</summary>
    public SaleFilters Filters { get; init; } = new SaleFilters();

    /// <summary>Days; <c>null</c>: any period.</summary>
    public int? Period { get; init; }

    /// <summary>Last check, ISO-8601 UTC.</summary>
    public string? CheckAt { get; init; }

    /// <summary>When the notification was sent, ISO-8601 UTC.</summary>
    public string? SatisfiedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string CreatedAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string UpdatedAt { get; init; } = "";
}

/// <summary>A purchase saved to run after a balance top-up.</summary>
public sealed class DeferredOrder
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>User id.</summary>
    public long UserId { get; init; }

    /// <summary>The top-up that triggers it.</summary>
    public long? PaymentOrderId { get; init; }

    /// <summary>Showcase seller.</summary>
    public long? ShopUserId { get; init; }

    /// <summary>Showcase proxy.</summary>
    public long? ProxyId { get; init; }

    /// <summary>Filters.</summary>
    public SaleFilters Filters { get; init; } = new SaleFilters();

    /// <summary>Days.</summary>
    public int Period { get; init; }

    /// <summary>USD.</summary>
    public string Price { get; init; } = "";

    /// <summary>Backend test hook; always <c>false</c> in production.</summary>
    public bool TestAllowReal { get; init; }

    /// <summary><c>new</c>, <c>pending</c>, <c>success</c>, <c>missing</c>, <c>low_balance</c>, <c>failed</c>, <c>expired</c>.</summary>
    public string Status { get; init; } = "";

    /// <summary>The order bought, once <c>success</c>.</summary>
    public long? OrderId { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string CreatedAt { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string UpdatedAt { get; init; } = "";
}
