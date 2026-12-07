using System;
using System.Collections.Generic;
using System.Linq;

namespace OnlineProxy.Api;

/// <summary>Options of <see cref="MockOnlineProxy"/>.</summary>
public sealed class MockOptions
{
    /// <summary>Token the mock accepts as <c>Authorization: Bearer &lt;ApiKey&gt;</c>. Default <c>mock-key</c>.</summary>
    public string ApiKey { get; set; } = "mock-key";

    /// <summary>Starting balance, USD, a decimal string. Default <c>"100.00"</c>.</summary>
    public string Balance { get; set; } = "100.00";

    /// <summary>What is on sale; replaces the defaults (DE private Vodafone/Berlin and US shared Verizon/New York, 5 in stock each).</summary>
    public IReadOnlyList<MockOffer>? Offers { get; set; }

    /// <summary>Start of the mock clock. Default <c>2026-01-01T00:00:00Z</c>. Moves only with <see cref="MockOnlineProxy.AdvanceClock"/>.</summary>
    public DateTimeOffset? Clock { get; set; }
}

/// <summary>What the mock sells: one offer per country and type.</summary>
public sealed class MockOffer
{
    /// <summary>ISO 3166-1 alpha-2.</summary>
    public string Country { get; set; } = "";

    /// <summary><c>private</c> or <c>shared</c>.</summary>
    public string Type { get; set; } = "private";

    /// <summary>Mobile operator.</summary>
    public string Operator { get; set; } = "";

    /// <summary>City.</summary>
    public string City { get; set; } = "";

    /// <summary>Region; default the city.</summary>
    public string? Region { get; set; }

    /// <summary>Protocols; a purchase gets the first one the filter allows.</summary>
    public IReadOnlyList<string> Protocol { get; set; } = new[] { "http", "socks5" };

    /// <summary>Period (days: 1, 7, 14, 30) → price of one proxy, USD (<c>"2.50"</c>).</summary>
    public IReadOnlyDictionary<int, string> Prices { get; set; } = new Dictionary<int, string>();

    /// <summary>Proxies in stock.</summary>
    public int Stock { get; set; }

    /// <summary>Server rotation within the city. Default <c>true</c> for private, <c>false</c> for shared.</summary>
    public bool? CityRotation { get; set; }

    internal string RegionOrCity => Region ?? City;

    internal bool HasCityRotation => CityRotation ?? Type == "private";

    internal MockOffer Copy() => new MockOffer
    {
        Country = Country,
        Type = Type,
        Operator = Operator,
        City = City,
        Region = Region,
        Protocol = Protocol.ToArray(),
        Prices = Prices.ToDictionary(p => p.Key, p => p.Value),
        Stock = Stock,
        CityRotation = CityRotation,
    };
}

/// <summary>A bought proxy (order) as the mock stores it. <see cref="MockOnlineProxy.Orders"/> returns snapshots.</summary>
public sealed class MockOrder
{
    internal MockOrder() { }

    /// <summary>Order id (= proxy id of the Client API).</summary>
    public long Id { get; internal set; }

    /// <summary>Proxy id of the <c>v1</c> API (<c>proxy_id</c>).</summary>
    public long ProxyId { get; internal set; }

    /// <summary>Country.</summary>
    public string Country { get; internal set; } = "";

    /// <summary>Region.</summary>
    public string Region { get; internal set; } = "";

    /// <summary>City.</summary>
    public string City { get; internal set; } = "";

    /// <summary>Operator.</summary>
    public string Operator { get; internal set; } = "";

    /// <summary><c>private</c> or <c>shared</c>.</summary>
    public string Type { get; internal set; } = "";

    /// <summary>Current protocol.</summary>
    public string Protocol { get; internal set; } = "";

    /// <summary>Protocols of the offer (targets of a protocol change).</summary>
    public IReadOnlyList<string> Protocols { get; internal set; } = Array.Empty<string>();

    /// <summary>Login.</summary>
    public string Login { get; internal set; } = "";

    /// <summary>Password.</summary>
    public string Password { get; internal set; } = "";

    /// <summary>Host.</summary>
    public string Host { get; internal set; } = "";

    /// <summary>Port.</summary>
    public int Port { get; internal set; }

    /// <summary>Rotation token, 64 characters.</summary>
    public string Token { get; internal set; } = "";

    /// <summary>Server rotation within the city.</summary>
    public bool CityRotation { get; internal set; }

    /// <summary>Automatic IP rotation, minutes.</summary>
    public int RotateIpFreq { get; internal set; }

    /// <summary>City rotation, hours.</summary>
    public int RotateCityFreq { get; internal set; }

    /// <summary>TCP-fingerprint profile.</summary>
    public string? Fingerprint { get; internal set; }

    /// <summary>Price paid, USD.</summary>
    public string Price => MockState.FromCents(PriceCents);

    /// <summary>Days.</summary>
    public int Period { get; internal set; }

    /// <summary>Auto-renewal period, days.</summary>
    public int? ProlongPeriod { get; internal set; }

    /// <summary>Batch purchase id.</summary>
    public long? BatchOrderId { get; internal set; }

    /// <summary>Start.</summary>
    public DateTimeOffset StartAt => DateTimeOffset.FromUnixTimeSeconds(StartSeconds);

    /// <summary>End; the order is finished once the mock clock reaches it.</summary>
    public DateTimeOffset StopAt => DateTimeOffset.FromUnixTimeSeconds(StopSeconds);

    internal long PriceCents { get; set; }

    /// <summary>Periods of the offer, for <c>prolong_period</c> validation.</summary>
    internal IReadOnlyList<int> Periods { get; set; } = Array.Empty<int>();

    internal long StartSeconds { get; set; }

    internal long StopSeconds { get; set; }

    internal long UpdatedSeconds { get; set; }

    /// <summary>Last <c>rotate?token=</c> (120 s window), <c>orders/{id}/rotate</c> (60 s), <c>rotate-city</c> (180 s).</summary>
    internal long? RotatedByTokenAt { get; set; }

    internal long? RotatedByOrderAt { get; set; }

    internal long? RotatedCityAt { get; set; }

    internal int ProtocolChanges { get; set; }

    internal MockOrder Snapshot()
    {
        var copy = (MockOrder)MemberwiseClone();
        copy.Protocols = Protocols.ToArray();
        return copy;
    }
}

/// <summary>One request the mock received.</summary>
public sealed class MockRequest
{
    internal MockRequest(string method, string path, IReadOnlyDictionary<string, IReadOnlyList<string>> query, string? body, IReadOnlyDictionary<string, string> headers)
    {
        Method = method;
        Path = path;
        Query = query;
        Body = body;
        Headers = headers;
    }

    /// <summary><c>GET</c>, <c>POST</c> or <c>PUT</c>.</summary>
    public string Method { get; }

    /// <summary>Path relative to <c>/api/</c>, e.g. <c>client/v1/balance</c>, <c>v1/sale/pools</c>.</summary>
    public string Path { get; }

    /// <summary>Query as sent, decoded: key (<c>geo_country[]</c> for lists) → values in order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Query { get; }

    /// <summary>JSON body as sent, <c>null</c> without one.</summary>
    public string? Body { get; }

    /// <summary>Request headers; names are case-insensitive.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }
}
