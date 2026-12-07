using System.Collections.Generic;

namespace OnlineProxy.Api;

/// <summary>Proxy filters. Every list: <c>null</c> or empty = any value.</summary>
public class ProxyFilter
{
    /// <summary>Countries, uppercase ISO 3166-1 alpha-2 (<c>geo_country</c>).</summary>
    public IReadOnlyList<string>? GeoCountry { get; init; }

    /// <summary>Region names (<c>geo_region</c>).</summary>
    public IReadOnlyList<string>? GeoRegion { get; init; }

    /// <summary>City names (<c>geo_city</c>).</summary>
    public IReadOnlyList<string>? GeoCity { get; init; }

    /// <summary>Mobile operator names (<c>geo_operator</c>).</summary>
    public IReadOnlyList<string>? GeoOperator { get; init; }

    /// <summary><c>private</c> and/or <c>shared</c>.</summary>
    public IReadOnlyList<string>? Type { get; init; }

    /// <summary><c>http</c> and/or <c>socks5</c>.</summary>
    public IReadOnlyList<string>? Protocol { get; init; }

    internal virtual FilterWire Wire() => new FilterWire(GeoCountry, GeoRegion, GeoCity, GeoOperator, Type, Protocol, null);
}

/// <summary>Filters of a purchase: <see cref="ProxyFilter"/> plus <see cref="CityRotation"/>.</summary>
public class OrderFilter : ProxyFilter
{
    /// <summary><c>true</c>: only proxies with server rotation within the city.</summary>
    public bool? CityRotation { get; init; }

    internal override FilterWire Wire() => new FilterWire(GeoCountry, GeoRegion, GeoCity, GeoOperator, Type, Protocol, CityRotation);
}

/// <summary>Filters of <see cref="SaleApi.OfferAsync"/>: <see cref="Type"/> is a single required value there.</summary>
public sealed class OfferFilter
{
    /// <summary><c>private</c> or <c>shared</c> (required).</summary>
    public string Type { get; init; } = "";

    /// <summary>Countries, uppercase ISO 3166-1 alpha-2.</summary>
    public IReadOnlyList<string>? GeoCountry { get; init; }

    /// <summary>Region names.</summary>
    public IReadOnlyList<string>? GeoRegion { get; init; }

    /// <summary>City names.</summary>
    public IReadOnlyList<string>? GeoCity { get; init; }

    /// <summary>Mobile operator names.</summary>
    public IReadOnlyList<string>? GeoOperator { get; init; }

    /// <summary><c>http</c> and/or <c>socks5</c>.</summary>
    public IReadOnlyList<string>? Protocol { get; init; }

    /// <summary><c>true</c>: only offers with city rotation.</summary>
    public bool? CityRotation { get; init; }

    internal FilterWire Wire() => new FilterWire(GeoCountry, GeoRegion, GeoCity, GeoOperator, null, Protocol, CityRotation);
}

/// <summary>Changes of <see cref="OrdersApi.UpdateAsync"/>; properties left unset are not sent and keep their values.</summary>
public sealed class UpdateOrderParams
{
    private int? _prolongPeriod;

    /// <summary>Automatic IP rotation, minutes (0–60); <c>0</c>: off.</summary>
    public int? RotateIpFreq { get; init; }

    /// <summary>City rotation, hours: 0, 2, 8, 12 or 24; <c>0</c>: off.</summary>
    public int? RotateCityFreq { get; init; }

    /// <summary>Auto-renewal period, days. Setting it to <c>null</c> explicitly turns auto-renewal off.</summary>
    public int? ProlongPeriod
    {
        get => _prolongPeriod;
        init
        {
            _prolongPeriod = value;
            ProlongPeriodSet = true;
        }
    }

    internal bool ProlongPeriodSet { get; private set; }
}
