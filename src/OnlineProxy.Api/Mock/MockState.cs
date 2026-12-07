using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OnlineProxy.Api;

/// <summary>
/// State of the mock backend: the single owner of everything the fake API remembers — balance, offers, orders
/// (= proxies) with their rotation times and fingerprints, recoveries, deferred orders, batch orders, subscriptions,
/// feedback, the failure queue, the request log, the id counter and the clock. Handlers (<see cref="MockHandlers"/>)
/// read and change it only through this object; <see cref="MockOnlineProxy"/> serialises access to it.
/// Deterministic: ids, logins, ports and rotation tokens come from one counter; time is a fixed epoch moved only by
/// <see cref="MockOnlineProxy.AdvanceClock"/>. Money is kept in integer cents.
/// </summary>
internal sealed class MockState
{
    internal const long UserId = 1;

    internal static readonly int[] AllPeriods = { 1, 7, 14, 30 };

    internal static readonly string[] Fingerprints = { "Windows 7", "Windows", "Linux", "MacOS X", "Android", "iOS (low speed!)" };

    /// <summary>2026-01-01T00:00:00Z.</summary>
    private const long Epoch = 1_767_225_600;

    private static readonly Regex Money = new Regex(@"^(-?)([0-9]+)(?:\.([0-9]{1,2}))?$", RegexOptions.CultureInvariant);

    private readonly long _startBalance;
    private readonly IReadOnlyList<MockOffer> _startOffers;
    private readonly long _startClock;

    internal MockState(MockOptions options)
    {
        ApiKey = options.ApiKey;
        _startBalance = ToCents(options.Balance) ?? throw new ArgumentException($"MockOnlineProxy: balance must be a decimal string, got {options.Balance}", nameof(options));
        _startOffers = (options.Offers ?? DefaultOffers()).Select(o => o.Copy()).ToList();
        _startClock = options.Clock?.ToUnixTimeSeconds() ?? Epoch;
        Reset();
    }

    internal string ApiKey { get; }

    /// <summary>Cents.</summary>
    internal long Balance { get; set; }

    internal List<MockOffer> Offers { get; private set; } = new List<MockOffer>();

    /// <summary>Keyed by id; ids only grow, so the sorted order is the creation order.</summary>
    internal SortedDictionary<long, MockOrder> Orders { get; } = new SortedDictionary<long, MockOrder>();

    /// <summary>Recovery id → (order id, replace allowed, created at).</summary>
    internal Dictionary<long, (long OrderId, bool ReplaceAllowed, long At)> Recoveries { get; } = new Dictionary<long, (long, bool, long)>();

    /// <summary>Order id → feedback.</summary>
    internal Dictionary<long, FeedbackState> Feedback { get; } = new Dictionary<long, FeedbackState>();

    internal List<DeferredState> Deferred { get; } = new List<DeferredState>();

    internal List<SubscriptionState> Subscriptions { get; } = new List<SubscriptionState>();

    internal List<MockRequest> Requests { get; } = new List<MockRequest>();

    internal List<Failure> Failures { get; } = new List<Failure>();

    /// <summary>Source of every id, login, port and token.</summary>
    internal long Seq { get; private set; }

    /// <summary>Seconds since the Unix epoch.</summary>
    internal long Now { get; set; }

    internal void Reset()
    {
        Balance = _startBalance;
        Offers = _startOffers.Select(o => o.Copy()).ToList();
        Orders.Clear();
        Recoveries.Clear();
        Feedback.Clear();
        Deferred.Clear();
        Subscriptions.Clear();
        Requests.Clear();
        Failures.Clear();
        Seq = 0;
        Now = _startClock;
    }

    internal long NextId() => ++Seq;

    /// <summary>Remove and return the first queued failure that applies to <paramref name="path"/>.</summary>
    internal Failure? TakeFailure(string path)
    {
        var i = Failures.FindIndex(f => f.Path == null || f.Path == path);
        if (i < 0) return null;
        var failure = Failures[i];
        Failures.RemoveAt(i);
        return failure;
    }

    /// <summary>Whether the order is running now (not expired).</summary>
    internal bool Active(MockOrder order) => order.StopSeconds > Now;

    /// <summary>Buy one proxy of <paramref name="offer"/> for <paramref name="period"/> at <paramref name="price"/> cents: stock −1, balance −price.</summary>
    internal MockOrder Buy(MockOffer offer, int period, long price, string protocol, long? batchOrderId = null)
    {
        var id = NextId();
        offer.Stock--;
        Balance -= price;
        var order = new MockOrder
        {
            Id = id,
            ProxyId = 10_000 + id,
            Country = offer.Country,
            Region = offer.RegionOrCity,
            City = offer.City,
            Operator = offer.Operator,
            Type = offer.Type,
            Protocol = protocol,
            Protocols = offer.Protocol.ToArray(),
            Login = "user" + id.ToString(CultureInfo.InvariantCulture),
            Password = "pass" + id.ToString(CultureInfo.InvariantCulture),
            Host = $"proxy{id.ToString(CultureInfo.InvariantCulture)}.mock.invalid",
            Port = (int)(10_000 + id),
            Token = "t" + id.ToString(CultureInfo.InvariantCulture).PadLeft(63, '0'),
            CityRotation = offer.HasCityRotation,
            PriceCents = price,
            Period = period,
            Periods = AllPeriods.Where(p => offer.Prices.ContainsKey(p)).ToArray(),
            BatchOrderId = batchOrderId,
            StartSeconds = Now,
            StopSeconds = Now + period * 86_400L,
            UpdatedSeconds = Now,
        };
        Orders[id] = order;
        return order;
    }

    internal static IReadOnlyList<MockOffer> DefaultOffers() => new[]
    {
        new MockOffer
        {
            Country = "DE",
            Type = "private",
            Operator = "Vodafone",
            City = "Berlin",
            Region = "Land Berlin",
            Protocol = new[] { "http", "socks5" },
            Prices = new Dictionary<int, string> { [1] = "2.50", [7] = "12.00", [30] = "40.00" },
            Stock = 5,
        },
        new MockOffer
        {
            Country = "US",
            Type = "shared",
            Operator = "Verizon",
            City = "New York",
            Region = "New York",
            Protocol = new[] { "http", "socks5" },
            Prices = new Dictionary<int, string> { [1] = "0.90", [7] = "5.00", [30] = "18.00" },
            Stock = 5,
        },
    };

    /// <summary><c>"2.50"</c> → 250. Only plain decimals with at most 2 fraction digits; anything else is <c>null</c>.</summary>
    internal static long? ToCents(string? money)
    {
        if (money == null) return null;
        var m = Money.Match(money);
        if (!m.Success || m.Groups[2].Value.Length > 15) return null;
        var cents = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 100 + long.Parse(m.Groups[3].Value.PadRight(2, '0'), CultureInfo.InvariantCulture);
        return m.Groups[1].Value == "-" ? -cents : cents;
    }

    /// <summary>250 → <c>"2.50"</c>.</summary>
    internal static string FromCents(long cents)
    {
        var abs = Math.Abs(cents);
        return (cents < 0 ? "-" : "") + (abs / 100).ToString(CultureInfo.InvariantCulture) + "." + (abs % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary><c>YYYY-MM-DDTHH:MM:SS.000000Z</c>, the form the backend sends.</summary>
    internal static string Iso(long seconds) =>
        DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + ".000000Z";
}

/// <summary>A queued failure: the next matching request answers <see cref="Status"/> with <see cref="Body"/>, or a non-JSON body when <see cref="Transport"/>.</summary>
internal sealed class Failure
{
    internal Failure(string? path, int status, JsonNode? body, bool transport)
    {
        Path = path;
        Status = status;
        Body = body;
        Transport = transport;
    }

    internal string? Path { get; }

    internal int Status { get; }

    internal JsonNode? Body { get; }

    internal bool Transport { get; }
}

internal sealed class FeedbackState
{
    internal long Id { get; set; }

    internal bool? Rating { get; set; }

    internal string? Review { get; set; }

    internal long CreatedAt { get; set; }

    internal long UpdatedAt { get; set; }
}

internal sealed class DeferredState
{
    internal long Id { get; set; }

    internal JsonObject Filters { get; set; } = new JsonObject();

    internal int Period { get; set; }

    internal long Price { get; set; }

    internal long At { get; set; }
}

internal sealed class SubscriptionState
{
    internal long Id { get; set; }

    internal string Email { get; set; } = "";

    internal JsonObject Filters { get; set; } = new JsonObject();

    internal int? Period { get; set; }

    internal long At { get; set; }
}
