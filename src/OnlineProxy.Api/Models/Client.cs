using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OnlineProxy.Api;

/// <summary>Account balance.</summary>
public sealed class Balance
{
    /// <summary>USD, a decimal string with 2 decimals (<c>"97.50"</c>); negative when below zero.</summary>
    [JsonPropertyName("balance")]
    public string Value { get; init; } = "";
}

/// <summary>A city of <see cref="AvailableFilters.GeoCity"/>.</summary>
public sealed class FilterCity
{
    /// <summary>City name.</summary>
    public string GeoCity { get; init; } = "";

    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string GeoCountry { get; init; } = "";
}

/// <summary>An operator of <see cref="AvailableFilters.GeoOperator"/>.</summary>
public sealed class FilterOperator
{
    /// <summary>Operator name.</summary>
    public string GeoOperator { get; init; } = "";

    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string GeoCountry { get; init; } = "";
}

/// <summary>
/// Filter values of proxies available for purchase. Every list is a list: the server may send any of them as an
/// object with numeric keys, which is read as its values in order.
/// </summary>
public sealed class AvailableFilters
{
    /// <summary>Countries; may contain <c>null</c> (a device without a country).</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<string?> GeoCountry { get; init; } = new List<string?>();

    /// <summary>Regions; may contain <c>null</c> (a device without a region).</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<string?> GeoRegion { get; init; } = new List<string?>();

    /// <summary>Cities with their country.</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<FilterCity> GeoCity { get; init; } = new List<FilterCity>();

    /// <summary>Operators with their country.</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<FilterOperator> GeoOperator { get; init; } = new List<FilterOperator>();

    /// <summary><c>private</c>, <c>shared</c>.</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<string> Type { get; init; } = new List<string>();

    /// <summary><c>http</c>, <c>socks5</c>.</summary>
    [JsonConverter(typeof(ListishConverter))]
    public IReadOnlyList<string> Protocol { get; init; } = new List<string>();
}

/// <summary>A purchase period with its current minimum price.</summary>
public sealed class Tariff
{
    /// <summary>Days.</summary>
    public int Period { get; init; }

    /// <summary>Minimum price for the period, USD: pass it unchanged to <see cref="ClientApi.OrderAsync"/>.</summary>
    public string Price { get; init; } = "";
}

/// <summary>A purchased proxy (Client API <c>ProxyResource</c>).</summary>
public sealed class Proxy
{
    /// <summary>Order id; the same id works in <see cref="OnlineProxyClient.Orders"/>.</summary>
    public long Id { get; init; }

    /// <summary>Login, <c>null</c> when not set.</summary>
    public string? Login { get; init; }

    /// <summary>Password, <c>null</c> when not set.</summary>
    public string? Password { get; init; }

    /// <summary><c>http</c> or <c>socks5</c>.</summary>
    public string Protocol { get; init; } = "";

    /// <summary>Host.</summary>
    public string Host { get; init; } = "";

    /// <summary>Port.</summary>
    public int Port { get; init; }

    /// <summary>Country, ISO 3166-1 alpha-2.</summary>
    public string GeoCountry { get; init; } = "";

    /// <summary>City.</summary>
    public string? GeoCity { get; init; }

    /// <summary>Mobile operator.</summary>
    public string? GeoOperator { get; init; }

    /// <summary><c>true</c>: private, <c>false</c>: shared.</summary>
    public bool Private { get; init; }

    /// <summary><c>/rotate</c> URL with the proxy token; <c>null</c> when IP rotation on demand is not supported. Keep it secret.</summary>
    public string? RotateIpUrl { get; init; }

    /// <summary>Automatic IP rotation, minutes (0–60); <c>0</c>: off.</summary>
    public int RotateIpFreq { get; init; }

    /// <summary>Fixed intervals enforced by the provider; <c>null</c> when configurable via <see cref="RotateIpFreq"/> or unsupported.</summary>
    public IReadOnlyList<int>? RotateIpFreqOptions { get; init; }

    /// <summary>Server rotation within the city is supported.</summary>
    public bool CityRotation { get; init; }

    /// <summary>City rotation frequency, hours: 0, 2, 8, 12 or 24; <c>0</c>: off.</summary>
    public int RotateCityFreq { get; init; }

    /// <summary>Start, ISO-8601 UTC.</summary>
    public string StartAt { get; init; } = "";

    /// <summary>End, ISO-8601 UTC.</summary>
    public string StopAt { get; init; } = "";
}

/// <summary>TCP-fingerprint profiles of a private proxy.</summary>
public sealed class FingerprintProfiles
{
    /// <summary>Values accepted by <see cref="ClientApi.SetFingerprintAsync"/>.</summary>
    public IReadOnlyList<string> Profiles { get; init; } = new List<string>();

    /// <summary>The current profile; <c>null</c>: the provider default.</summary>
    public string? Current { get; init; }
}
