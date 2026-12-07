using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OnlineProxy.Api;

/// <summary>The HTTP answer of a handler: a JSON body, or a text body (vpn-config), or nothing (204).</summary>
internal sealed class Reply
{
    internal Reply(int status, JsonNode? json = null, string? text = null, Dictionary<string, string>? headers = null)
    {
        Status = status;
        Json = json;
        Text = text;
        Headers = headers ?? new Dictionary<string, string>();
    }

    internal int Status { get; }

    internal JsonNode? Json { get; }

    internal string? Text { get; }

    internal Dictionary<string, string> Headers { get; }
}

/// <summary>
/// The mock's routes: method + path (relative to <c>/api/</c>) → handler. A handler gets the state, the request and
/// the path id and returns the HTTP answer the real backend would send. Shapes follow <c>openapi/*.yml</c> and the
/// live captures; behaviour follows <c>CONVENTIONS.md</c> "Backend facts". Auth, queued failures and unknown routes
/// are the transport's job (<see cref="MockOnlineProxy"/>), not the handlers'.
/// </summary>
internal static class MockHandlers
{
    internal sealed class Route
    {
        internal Route(string[] methods, string pattern, Func<MockState, MockRequest, long, Reply> handler, bool isPublic = false)
        {
            Methods = methods;
            Pattern = new Regex("^" + pattern + "$", RegexOptions.CultureInvariant);
            Handler = handler;
            Public = isPublic;
        }

        internal string[] Methods { get; }

        internal Regex Pattern { get; }

        internal Func<MockState, MockRequest, long, Reply> Handler { get; }

        /// <summary>Answers without a bearer token.</summary>
        internal bool Public { get; }
    }

    private static readonly string[] ListKeys = { "geo_country", "geo_region", "geo_city", "geo_operator", "type", "protocol" };
    private static readonly long[] CityFreqs = { 0, 2, 8, 12, 24 };
    private static readonly long[] Counts1To10 = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
    private static readonly long[] Counts2To10 = { 2, 3, 4, 5, 6, 7, 8, 9, 10 };
    private static readonly string[] BoolTrue = { "1", "true", "on", "yes" };
    private static readonly string[] BoolAny = { "1", "true", "on", "yes", "0", "false", "off", "no" };
    private static readonly string[] DeferredStatuses = { "new", "pending", "success", "missing", "low_balance", "failed", "expired" };
    private static readonly Regex Integer = new Regex(@"^-?[0-9]+$", RegexOptions.CultureInvariant);
    private static readonly Regex PriceFormat = new Regex(@"^[0-9]+(\.[0-9]{1,2})?$", RegexOptions.CultureInvariant);
    private static readonly Regex Email = new Regex(@"^[^@\s]+@[^@\s]+$", RegexOptions.CultureInvariant);
    private static readonly Regex Zone = new Regex(@"([zZ]|[+-][0-9]{2}:?[0-9]{2})$", RegexOptions.CultureInvariant);

    private const long MinCents = 30;
    private const int FeePercent = 30;
    private const int PerPage = 15;
    private const int MaxSubscriptions = 25;
    private const string Site = "https://onlineproxy.io/api/";

    // ----- replies -----

    private static Reply Ok(JsonNode? json, int status = 200) => new Reply(status, json);

    private static Reply Fail(int status, string message, Dictionary<string, string>? headers = null) =>
        new Reply(status, new JsonObject { ["message"] = message }, null, headers);

    private static Reply NotFound(string model = "Order") => Fail(404, model + " not found.");

    private static Reply Data(JsonNode? data, int status = 200) => Ok(new JsonObject { ["data"] = data }, status);

    /// <summary>422 in Laravel's shape: <c>message</c> is the first error plus "(and N more errors)".</summary>
    private static Reply Invalid(Dictionary<string, string> errors)
    {
        var more = errors.Count - 1;
        var first = errors.Values.First();
        var message = more > 0 ? $"{first} (and {more} more error{(more > 1 ? "s" : "")})" : first;
        var map = new JsonObject();
        foreach (var e in errors) map[e.Key] = new JsonArray(e.Value);
        return new Reply(422, new JsonObject { ["message"] = message, ["errors"] = map });
    }

    private static Reply Invalid(string field, string message) => Invalid(new Dictionary<string, string> { [field] = message });

    /// <summary>429 for a per-proxy cooldown: remaining seconds in the message and <c>Retry-After</c>.</summary>
    private static Reply? Cooldown(MockState state, long? last, long window)
    {
        if (last == null || state.Now - last.Value >= window) return null;
        var left = (window - (state.Now - last.Value)).ToString(CultureInfo.InvariantCulture);
        return Fail(429, $"Too many attempts. Try again in {left} seconds.", new Dictionary<string, string> { ["Retry-After"] = left });
    }

    // ----- request reading -----

    private static JsonObject BodyOf(MockRequest req)
    {
        if (req.Body == null) return new JsonObject();
        try
        {
            return JsonNode.Parse(req.Body) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    /// <summary>A body value: <c>present</c> is false when the key is absent.</summary>
    private static JsonNode? Field(JsonObject body, string key, out bool present)
    {
        present = body.TryGetPropertyValue(key, out var value);
        return value;
    }

    private static JsonNode? Field(JsonObject body, string key) => Field(body, key, out _);

    /// <summary>First value of <paramref name="key"/> in the query, as a JSON string; <c>null</c> when absent.</summary>
    private static JsonNode? Q(MockRequest req, string key) =>
        req.Query.TryGetValue(key, out var values) && values.Count > 0 ? JsonValue.Create(values[0]) : null;

    private static string? QText(MockRequest req, string key) => req.Query.TryGetValue(key, out var values) && values.Count > 0 ? values[0] : null;

    private static JsonValueKind Kind(JsonNode? value) => value == null ? JsonValueKind.Null : value.GetValueKind();

    private static string? Str(JsonNode? value) => Kind(value) == JsonValueKind.String ? value!.GetValue<string>() : null;

    private static bool Blank(JsonNode? value) => value == null || Str(value) == "";

    /// <summary>Laravel's <c>integer</c>: a JSON integer or an integer string.</summary>
    private static long? Int(JsonNode? value)
    {
        if (Kind(value) == JsonValueKind.Number) return value!.AsValue().TryGetValue<long>(out var n) ? n : null;
        var s = Str(value);
        return s != null && Integer.IsMatch(s) && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p) ? p : null;
    }

    /// <summary>Laravel's <c>integer</c> + <c>in</c> rule.</summary>
    private static long? IntIn(JsonNode? value, IEnumerable<long> allowed)
    {
        var n = Int(value);
        return n != null && allowed.Contains(n.Value) ? n : null;
    }

    /// <summary>Wire filters: lists by key, plus <c>city_rotation</c>.</summary>
    private sealed class WireFilter
    {
        internal Dictionary<string, List<string>> Lists { get; } = new Dictionary<string, List<string>>();

        internal bool? CityRotation { get; set; }

        internal IReadOnlyList<string>? Get(string key) => Lists.TryGetValue(key, out var v) ? v : null;
    }

    private static WireFilter QueryFilter(MockRequest req, string? prefix = null)
    {
        var f = new WireFilter();
        foreach (var k in ListKeys)
        {
            var key = (prefix == null ? k : $"{prefix}[{k}]") + "[]";
            if (req.Query.TryGetValue(key, out var values) && values.Count > 0) f.Lists[k] = values.ToList();
        }
        return f;
    }

    /// <summary><c>filters</c> of a JSON body: 422 errors when a list is not an array of strings.</summary>
    private static WireFilter BodyFilter(JsonObject body, Dictionary<string, string> errors)
    {
        var f = new WireFilter();
        var raw = Field(body, "filters");
        if (raw == null) return f;
        if (!(raw is JsonObject obj))
        {
            errors["filters"] = "The filters field must be an array.";
            return f;
        }
        foreach (var k in ListKeys)
        {
            var v = Field(obj, k);
            if (v == null) continue;
            if (!(v is JsonArray array) || array.Any(x => Str(x) == null)) errors["filters." + k] = $"The filters.{k} field must be an array.";
            else if (array.Count > 0) f.Lists[k] = array.Select(x => Str(x)!).ToList();
        }
        var rotation = Field(obj, "city_rotation", out var present);
        if (present)
        {
            var kind = Kind(rotation);
            var text = kind == JsonValueKind.String ? Str(rotation) : rotation?.ToJsonString();
            if (kind == JsonValueKind.True || kind == JsonValueKind.False) f.CityRotation = kind == JsonValueKind.True;
            else if (text != null && BoolAny.Contains(text)) f.CityRotation = BoolTrue.Contains(text);
            else errors["filters.city_rotation"] = "The filters.city_rotation field must be true or false.";
        }
        return f;
    }

    /// <summary>A money string from the body (a JSON number is rejected) or the query: positive, ≤ 999999.99, cents.</summary>
    private static long Price(JsonNode? value, Dictionary<string, string> errors)
    {
        if (Blank(value))
        {
            errors["price"] = "The price field is required.";
            return 0;
        }
        var s = Str(value);
        var cents = s != null && PriceFormat.IsMatch(s) ? MockState.ToCents(s) : null;
        if (cents == null || cents <= 0 || cents > 99_999_999)
        {
            errors["price"] = "The price field format is invalid.";
            return 0;
        }
        return cents.Value;
    }

    private static int? Period(JsonNode? value, Dictionary<string, string> errors, bool required = true)
    {
        if (Blank(value))
        {
            if (required) errors["period"] = "The period field is required.";
            return null;
        }
        var p = IntIn(value, MockState.AllPeriods.Select(x => (long)x));
        if (p == null) errors["period"] = "The selected period is invalid.";
        return (int?)p;
    }

    // ----- catalog -----

    private static bool Matches(MockOffer offer, WireFilter f)
    {
        bool Has(string key, string value) => f.Get(key) is { Count: > 0 } list ? list.Contains(value) : true;
        var protocols = f.Get("protocol");
        return Has("geo_country", offer.Country) &&
            Has("geo_region", offer.RegionOrCity) &&
            Has("geo_city", offer.City) &&
            Has("geo_operator", offer.Operator) &&
            Has("type", offer.Type) &&
            (protocols == null || offer.Protocol.Any(protocols.Contains)) &&
            (f.CityRotation != true || offer.HasCityRotation);
    }

    private static List<MockOffer> InStock(MockState state, WireFilter f) => state.Offers.Where(o => o.Stock > 0 && Matches(o, f)).ToList();

    private static long? OfferPrice(MockOffer offer, int period) => offer.Prices.TryGetValue(period, out var p) ? MockState.ToCents(p) : null;

    /// <summary>Minimum price of <paramref name="period"/> among <paramref name="offers"/>, cents; <c>null</c> when none sells it.</summary>
    private static long? MinPrice(IEnumerable<MockOffer> offers, int period)
    {
        var prices = offers.Select(o => OfferPrice(o, period)).Where(c => c != null).ToList();
        return prices.Count > 0 ? prices.Min() : null;
    }

    /// <summary>The protocol a purchase gets: the first one of the offer the filter allows.</summary>
    private static string PickProtocol(MockOffer offer, WireFilter f)
    {
        var allowed = f.Get("protocol");
        return offer.Protocol.FirstOrDefault(p => allowed == null || allowed.Contains(p)) ?? offer.Protocol.FirstOrDefault() ?? "http";
    }

    private static JsonArray Strings(IEnumerable<string> values) => new JsonArray(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    private static JsonObject SaleFilters(WireFilter f)
    {
        var o = new JsonObject();
        foreach (var k in ListKeys) o[k] = Strings(f.Get(k) ?? Array.Empty<string>());
        o["city_rotation"] = f.CityRotation ?? false;
        return o;
    }

    // ----- views -----

    private static JsonObject ProxyView(MockOrder o) => new JsonObject
    {
        ["id"] = o.Id,
        ["login"] = o.Login,
        ["password"] = o.Password,
        ["protocol"] = o.Protocol,
        ["host"] = o.Host,
        ["port"] = o.Port,
        ["geo_country"] = o.Country,
        ["geo_city"] = o.City,
        ["geo_operator"] = o.Operator,
        ["private"] = o.Type == "private",
        ["rotate_ip_url"] = $"{Site}client/v1/rotate?token={o.Token}",
        ["rotate_ip_freq"] = o.RotateIpFreq,
        ["rotate_ip_freq_options"] = null,
        ["city_rotation"] = o.CityRotation,
        ["rotate_city_freq"] = o.RotateCityFreq,
        ["start_at"] = MockState.Iso(o.StartSeconds),
        ["stop_at"] = MockState.Iso(o.StopSeconds),
    };

    private static JsonObject OrderView(MockOrder o)
    {
        var fee = Math.Max(MinCents, (long)Math.Round(o.PriceCents * FeePercent / 100.0, MidpointRounding.AwayFromZero));
        var rotatedAt = Math.Max(o.RotatedByTokenAt ?? -1, o.RotatedByOrderAt ?? -1);
        return new JsonObject
        {
            ["id"] = o.Id,
            ["proxy_id"] = o.ProxyId,
            ["user_id"] = MockState.UserId,
            ["login"] = o.Login,
            ["password"] = o.Password,
            ["protocol"] = o.Protocol,
            ["host"] = o.Host,
            ["port"] = o.Port,
            ["ip_version"] = "IPv4",
            ["private"] = o.Type == "private",
            ["geo_country"] = o.Country,
            ["geo_region"] = o.Region,
            ["geo_city"] = o.City,
            ["geo_operator"] = o.Operator,
            ["rotate_ip_token"] = o.Token,
            ["rotate_ip_freq"] = o.RotateIpFreq,
            ["ip_rotated_at"] = rotatedAt < 0 ? null : MockState.Iso(rotatedAt),
            ["city_rotation"] = o.CityRotation,
            ["rotate_city_freq"] = o.RotateCityFreq,
            ["city_rotated_at"] = o.RotatedCityAt == null ? null : MockState.Iso(o.RotatedCityAt.Value),
            ["credentials_changed_at"] = null,
            ["credentials_change_seen_at"] = null,
            ["fingerprint"] = o.Fingerprint,
            ["price"] = MockState.FromCents(o.PriceCents),
            ["fee"] = MockState.FromCents(fee),
            ["income"] = MockState.FromCents(o.PriceCents - fee),
            ["bonus"] = null,
            ["prolong_period"] = o.ProlongPeriod,
            ["prolong_status"] = null,
            ["prolong_order_id"] = null,
            ["period"] = o.Period,
            ["batch_order_id"] = o.BatchOrderId,
            ["stop_at"] = MockState.Iso(o.StopSeconds),
            ["created_at"] = MockState.Iso(o.StartSeconds),
            ["updated_at"] = MockState.Iso(o.UpdatedSeconds),
        };
    }

    private static JsonObject BuyerOrderView(MockOrder o)
    {
        var view = OrderView(o);
        view["proxy"] = new JsonObject { ["id"] = o.ProxyId, ["hostname"] = null };
        view["cashback"] = null;
        view["debit_bonus_transaction"] = null;
        view["credit_bonus_transaction"] = null;
        return view;
    }

    // ----- client API -----

    private static Reply Filters(MockState state, MockRequest req)
    {
        var offers = InStock(state, QueryFilter(req));
        var countries = offers.Select(o => o.Country).Distinct().ToList();
        // The backend de-duplicates with array_unique and keeps the keys: reproduce the object form for > 2 countries.
        JsonNode geoCountry = Strings(countries);
        if (countries.Count > 2)
        {
            var obj = new JsonObject();
            for (var i = 0; i < countries.Count; i++) obj[(i * 2).ToString(CultureInfo.InvariantCulture)] = countries[i];
            geoCountry = obj;
        }
        var cities = new JsonArray();
        foreach (var o in offers.GroupBy(o => (o.City, o.Country)).Select(g => g.Key)) cities.Add(new JsonObject { ["geo_city"] = o.City, ["geo_country"] = o.Country });
        var operators = new JsonArray();
        foreach (var o in offers.GroupBy(o => (o.Operator, o.Country)).Select(g => g.Key)) operators.Add(new JsonObject { ["geo_operator"] = o.Operator, ["geo_country"] = o.Country });
        return Ok(new JsonObject
        {
            ["geo_country"] = geoCountry,
            ["geo_region"] = Strings(offers.Select(o => o.RegionOrCity).Distinct()),
            ["geo_city"] = cities,
            ["geo_operator"] = operators,
            ["type"] = Strings(offers.Select(o => o.Type).Distinct()),
            ["protocol"] = Strings(offers.SelectMany(o => o.Protocol).Distinct()),
        });
    }

    private static Reply Tariffs(MockState state, MockRequest req)
    {
        var offers = InStock(state, QueryFilter(req));
        var list = new JsonArray();
        foreach (var p in MockState.AllPeriods)
        {
            var min = MinPrice(offers, p);
            if (min != null) list.Add(new JsonObject { ["period"] = p, ["price"] = MockState.FromCents(min.Value) });
        }
        return Ok(list);
    }

    private static Reply Order(MockState state, MockRequest req)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        var f = BodyFilter(body, errors);
        var p = Period(Field(body, "period"), errors);
        var cents = Price(Field(body, "price"), errors);
        if (errors.Count > 0) return Invalid(errors);

        var offers = InStock(state, f);
        var min = MinPrice(offers, p!.Value);
        var offer = offers.FirstOrDefault(o => OfferPrice(o, p.Value) == min);
        if (offer == null || min != cents) return Fail(400, "No proxies available to order");
        if (state.Balance < cents) return Fail(400, "Low Balance");
        return Ok(ProxyView(state.Buy(offer, p.Value, cents, PickProtocol(offer, f))), 201);
    }

    private static Reply Proxies(MockState state, MockRequest req)
    {
        var expired = QText(req, "expired");
        if (expired != null && expired != "0" && expired != "1") return Invalid("expired", "The selected expired is invalid.");
        var list = state.Orders.Values.Where(o => expired == "1" ? !state.Active(o) : state.Active(o)).Select(o => (JsonNode?)ProxyView(o)).ToArray();
        return Ok(new JsonArray(list));
    }

    private static void UpdateFreqs(MockOrder o, JsonObject body, Dictionary<string, string> errors)
    {
        var ipFreq = Field(body, "rotate_ip_freq", out var hasIp);
        if (hasIp)
        {
            var n = Kind(ipFreq) == JsonValueKind.Number ? Int(ipFreq) : null;
            if (n == null) errors["rotate_ip_freq"] = "The rotate ip freq field must be an integer.";
            else if (n > 60) errors["rotate_ip_freq"] = "The rotate ip freq must not be greater than 60.";
            else if (n < 0) errors["rotate_ip_freq"] = "The rotate ip freq must be at least 0.";
        }
        var cityFreq = Field(body, "rotate_city_freq", out var hasCity);
        if (hasCity)
        {
            var n = IntIn(cityFreq, CityFreqs);
            if (n == null) errors["rotate_city_freq"] = "The selected rotate city freq is invalid.";
            else if (n != 0 && !o.CityRotation) errors["rotate_city_freq"] = "Proxy does not support server rotation within the city.";
        }
    }

    private static void ApplyFreqs(MockState state, MockOrder o, JsonObject body)
    {
        if (Field(body, "rotate_ip_freq", out var hasIp) is var ip && hasIp) o.RotateIpFreq = (int)Int(ip)!.Value;
        if (Field(body, "rotate_city_freq", out var hasCity) is var city && hasCity) o.RotateCityFreq = (int)Int(city)!.Value;
        o.UpdatedSeconds = state.Now;
    }

    private static Reply UpdateProxy(MockState state, MockRequest req, MockOrder o)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        UpdateFreqs(o, body, errors);
        if (errors.Count > 0) return Invalid(errors);
        if (!state.Active(o)) return Fail(400, "Proxy expired.");
        ApplyFreqs(state, o, body);
        return Ok(ProxyView(o));
    }

    private static Reply RotateCity(MockState state, MockOrder o)
    {
        if (!o.CityRotation) return Fail(400, "Proxy does not support server rotation within the city.");
        if (!state.Active(o)) return Fail(400, "Order is not on sale");
        var wait = Cooldown(state, o.RotatedCityAt, 180);
        if (wait != null) return wait;
        o.RotatedCityAt = state.Now;
        return Ok(new JsonObject { ["message"] = "Proxy server within the city will be changed soon." }, 202);
    }

    private static Reply FingerprintProfiles(MockOrder o) =>
        o.Type != "private"
            ? Fail(400, "Provider doesn't support fingerprint.")
            : Ok(new JsonObject { ["profiles"] = Strings(MockState.Fingerprints), ["current"] = o.Fingerprint });

    private static Reply SetFingerprint(MockState state, MockRequest req, MockOrder o)
    {
        var value = Field(BodyOf(req), "fingerprint", out var present);
        if (!present) return Invalid("fingerprint", "The fingerprint field must be present.");
        if (o.Type != "private")
        {
            return value == null ? Fail(400, "Provider doesn't support fingerprint.") : Invalid("fingerprint", "Provider doesn't support fingerprint.");
        }
        var text = Str(value);
        if (value != null && (text == null || !MockState.Fingerprints.Contains(text))) return Invalid("fingerprint", "Invalid fingerprint value.");
        if (!state.Active(o)) return Fail(400, "Order is not on sale");
        o.Fingerprint = text;
        o.UpdatedSeconds = state.Now;
        return new Reply(204);
    }

    private static Reply RotateByToken(MockState state, MockRequest req)
    {
        var fromBody = Field(BodyOf(req), "token");
        var token = fromBody ?? Q(req, "token");
        if (Blank(token)) return Invalid("token", "The token field is required.");
        var text = Str(token);
        if (text == null) return Invalid("token", "The token field must be a string.");
        if (text.Length != 64) return Invalid("token", "The token field must be 64 characters.");
        var o = state.Orders.Values.FirstOrDefault(x => x.Token == text);
        if (o == null || !state.Active(o)) return Fail(400, "Proxy expired or doesn't exist.");
        var wait = Cooldown(state, o.RotatedByTokenAt, 120);
        if (wait != null) return wait;
        o.RotatedByTokenAt = state.Now;
        return Ok(new JsonObject { ["message"] = "Proxy IP-address will be rotated soon." }, 202);
    }

    // ----- sale -----

    private static Reply Catalog(MockState state)
    {
        var types = new[] { "shared", "private" };
        string? PriceOf(string country, string type, IEnumerable<int> periods)
        {
            var offers = state.Offers.Where(o => o.Country == country && o.Type == type && o.Stock > 0).ToList();
            var prices = periods.Select(p => MinPrice(offers, p)).Where(c => c != null).ToList();
            return prices.Count > 0 ? MockState.FromCents(prices.Min()!.Value) : null;
        }
        JsonArray TypePrices(string country, IEnumerable<int> periods) =>
            new JsonArray(types.Select(t => (JsonNode?)new JsonObject { ["type"] = t, ["price"] = PriceOf(country, t, periods) }).ToArray());
        var catalogPeriods = new[] { 1, 7, 30 };
        var list = new JsonArray();
        foreach (var country in state.Offers.Select(o => o.Country).Distinct())
        {
            list.Add(new JsonObject
            {
                ["country"] = country,
                ["types"] = TypePrices(country, catalogPeriods),
                ["periods"] = new JsonArray(catalogPeriods.Select(p => (JsonNode?)new JsonObject { ["period"] = p, ["types"] = TypePrices(country, new[] { p }) }).ToArray()),
            });
        }
        return Ok(list);
    }

    private static Reply Pools(MockState state, MockRequest req)
    {
        var errors = new Dictionary<string, string>();
        var p = Period(Q(req, "period"), errors, false);
        var rotation = QText(req, "city_rotation");
        if (rotation != null && !BoolAny.Contains(rotation)) errors["city_rotation"] = "The city rotation field must be true or false.";
        if (errors.Count > 0) return Invalid(errors);
        var f = QueryFilter(req);
        f.CityRotation = rotation != null && BoolTrue.Contains(rotation);
        var items = new List<(string Country, string Type, long Price, int Period, int Count)>();
        foreach (var per in p == null ? MockState.AllPeriods : new[] { p.Value })
        {
            foreach (var o in InStock(state, f))
            {
                var cents = OfferPrice(o, per);
                if (cents == null) continue;
                var i = items.FindIndex(x => x.Period == per && x.Country == o.Country && x.Type == o.Type && x.Price == cents);
                if (i >= 0) items[i] = (o.Country, o.Type, cents.Value, per, items[i].Count + o.Stock);
                else items.Add((o.Country, o.Type, cents.Value, per, o.Stock));
            }
        }
        return Data(new JsonArray(items.Select(x => (JsonNode?)new JsonObject
        {
            ["filters"] = new JsonObject { ["geo_country"] = x.Country, ["type"] = x.Type },
            ["count"] = x.Count,
            ["price"] = MockState.FromCents(x.Price),
            ["period"] = x.Period,
        }).ToArray()));
    }

    /// <summary>In-stock offers of the pool with exactly <paramref name="cents"/> for <paramref name="period"/>, and their total stock.</summary>
    private static (List<MockOffer> Offers, int Stock) Pool(MockState state, WireFilter f, int period, long cents)
    {
        var offers = InStock(state, f).Where(o => OfferPrice(o, period) == cents).ToList();
        return (offers, offers.Sum(o => o.Stock));
    }

    private static Reply OfferHandler(MockState state, MockRequest req)
    {
        var errors = new Dictionary<string, string>();
        var type = QText(req, "filters[type]");
        if (string.IsNullOrEmpty(type)) errors["filters.type"] = "The filters.type field is required.";
        else if (type != "private" && type != "shared") errors["filters.type"] = "The selected filters.type is invalid.";
        var p = Period(Q(req, "period"), errors);
        var cents = Price(Q(req, "price"), errors);
        var countRaw = Q(req, "count");
        var count = IntIn(countRaw, Counts1To10);
        if (countRaw == null) errors["count"] = "The count field is required.";
        else if (count == null) errors["count"] = "The count field must be between 1 and 10.";
        if (errors.Count > 0) return Invalid(errors);

        var rotation = QText(req, "filters[city_rotation]");
        var f = QueryFilter(req, "filters");
        f.Lists["type"] = new List<string> { type! };
        f.CityRotation = rotation != null && BoolTrue.Contains(rotation);
        var (offers, stock) = Pool(state, f, p!.Value, cents);
        if (stock < count) return Fail(400, "No proxies available to order");
        var isPrivate = type == "private";
        return Ok(new JsonObject
        {
            ["geo_city"] = Strings(offers.Select(o => o.City).Distinct()),
            ["geo_operator"] = Strings(offers.Select(o => o.Operator).Distinct()),
            ["rotate"] = isPrivate
                ? new JsonObject { ["configurable"] = true, ["freq"] = null }
                : new JsonObject { ["configurable"] = false, ["freq"] = new JsonArray(5, 10, 15) },
            ["network"] = Strings(new[] { "4g" }),
            ["vpn"] = false,
            ["fingerprint_supported"] = isPrivate,
        });
    }

    /// <summary>Body of <c>sale/order</c> and <c>deferred-orders</c>: filters, period, price, showcase ids.</summary>
    private static (WireFilter F, int Period, long Cents, Dictionary<string, string> Errors) SaleBody(MockRequest req)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        var f = BodyFilter(body, errors);
        var p = Period(Field(body, "period"), errors);
        var cents = Price(Field(body, "price"), errors);
        var hasProxy = Field(body, "proxy_id") != null;
        var hasShop = Field(body, "referrer_shop_id") != null;
        if (hasProxy && !hasShop) errors["referrer_shop_id"] = "The referrer shop id field is required when proxy id is present.";
        if (hasShop && !hasProxy) errors["proxy_id"] = "The proxy id field is required when referrer shop id is present.";
        // Showcases are not modelled: no proxy belongs to a seller.
        if (hasProxy && hasShop) errors["proxy_id"] = "The proxy_id is invalid.";
        return (f, p ?? 0, cents, errors);
    }

    private static Reply SaleOrder(MockState state, MockRequest req)
    {
        var (f, p, cents, errors) = SaleBody(req);
        if (errors.Count > 0) return Invalid(errors);
        var offer = Pool(state, f, p, cents).Offers.FirstOrDefault();
        if (offer == null || cents < MinCents) return Fail(400, "No proxies available to order");
        if (state.Balance < cents) return Fail(400, "Insufficient funds.");
        return Data(OrderView(state.Buy(offer, p, cents, PickProtocol(offer, f))), 201);
    }

    private static Reply BatchOrder(MockState state, MockRequest req)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        var f = BodyFilter(body, errors);
        var p = Period(Field(body, "period"), errors);
        var cents = Price(Field(body, "price"), errors);
        var countRaw = Field(body, "count", out var hasCount);
        var count = IntIn(countRaw, Counts2To10);
        if (!hasCount) errors["count"] = "The count field is required.";
        else if (count == null) errors["count"] = "The count field must be between 2 and 10.";
        if (errors.Count > 0) return Invalid(errors);

        var (offers, stock) = Pool(state, f, p!.Value, cents);
        if (stock < count || cents < MinCents) return Fail(400, "No proxies available to order");
        if (state.Balance < cents * count) return Fail(400, "Insufficient funds.");
        // The real job runs in the background; the mock buys all `count` at once (all or nothing).
        var id = state.NextId();
        for (var i = 0; i < count; i++)
        {
            var o = offers.First(x => x.Stock > 0);
            state.Buy(o, p.Value, cents, PickProtocol(o, f), id);
        }
        return Data(new JsonObject
        {
            ["id"] = id,
            ["user_id"] = MockState.UserId,
            ["filters"] = SaleFilters(f),
            ["period"] = p,
            ["price"] = MockState.FromCents(cents),
            ["count"] = count,
            ["status"] = "new",
            ["created_at"] = MockState.Iso(state.Now),
            ["updated_at"] = MockState.Iso(state.Now),
        }, 201);
    }

    private static JsonObject SubscriptionView(SubscriptionState s) => new JsonObject
    {
        ["id"] = s.Id,
        ["user_id"] = MockState.UserId,
        ["email"] = s.Email,
        ["filters"] = s.Filters.DeepClone(),
        ["period"] = s.Period,
        ["check_at"] = null,
        ["satisfied_at"] = null,
        ["created_at"] = MockState.Iso(s.At),
        ["updated_at"] = MockState.Iso(s.At),
    };

    private static Reply Subscribe(MockState state, MockRequest req)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        var f = BodyFilter(body, errors);
        var p = Period(Field(body, "period"), errors, false);
        var email = Field(body, "email");
        var text = Str(email);
        if (Blank(email)) errors["email"] = "The email field is required.";
        else if (text == null || !Email.IsMatch(text)) errors["email"] = "The email field must be a valid email address.";
        if (errors.Count > 0) return Invalid(errors);

        var stocked = InStock(state, f).Any(o => p == null ? o.Prices.Count > 0 : OfferPrice(o, p.Value) != null);
        if (stocked) return Fail(400, "Proxy in stock");
        var filters = SaleFilters(f);
        var same = state.Subscriptions.FirstOrDefault(s => s.Email == text && s.Period == p && s.Filters.ToJsonString() == filters.ToJsonString());
        if (same != null) return Data(SubscriptionView(same));
        if (state.Subscriptions.Count >= MaxSubscriptions) return Fail(429, "The limit of 25 active subscriptions has been reached");
        var sub = new SubscriptionState { Id = state.NextId(), Email = text!, Filters = filters, Period = p, At = state.Now };
        state.Subscriptions.Add(sub);
        return Data(SubscriptionView(sub), 201);
    }

    private static JsonObject DeferredView(DeferredState d) => new JsonObject
    {
        ["id"] = d.Id,
        ["user_id"] = MockState.UserId,
        ["payment_order_id"] = null,
        ["shop_user_id"] = null,
        ["proxy_id"] = null,
        ["filters"] = d.Filters.DeepClone(),
        ["period"] = d.Period,
        ["price"] = MockState.FromCents(d.Price),
        ["test_allow_real"] = false,
        // Nothing links it to a top-up in the mock, so it stays `new`.
        ["status"] = "new",
        ["order_id"] = null,
        ["created_at"] = MockState.Iso(d.At),
        ["updated_at"] = MockState.Iso(d.At),
    };

    private static Reply DeferredOrders(MockState state, MockRequest req)
    {
        var status = QText(req, "status");
        var recent = QText(req, "recent");
        var errors = new Dictionary<string, string>();
        if (status != null && !DeferredStatuses.Contains(status)) errors["status"] = "The selected status is invalid.";
        if (recent != null && recent != "0" && recent != "1") errors["recent"] = "The recent field must be true or false.";
        if (errors.Count > 0) return Invalid(errors);
        var list = state.Deferred
            .Where(_ => status == null || status == "new")
            .Where(d => recent != "1" || state.Now - d.At <= 30 * 60)
            .Select(d => (JsonNode?)DeferredView(d))
            .ToArray();
        return Data(new JsonArray(list));
    }

    private static Reply CreateDeferredOrder(MockState state, MockRequest req)
    {
        var (f, p, cents, errors) = SaleBody(req);
        if (errors.Count > 0) return Invalid(errors);
        if (Pool(state, f, p, cents).Offers.Count == 0) return Fail(400, "No proxies available to order");
        var d = new DeferredState { Id = state.NextId(), Filters = SaleFilters(f), Period = p, Price = cents, At = state.Now };
        state.Deferred.Add(d);
        return Data(DeferredView(d), 201);
    }

    // ----- orders -----

    /// <summary><c>from</c>/<c>to</c> as seconds; a value without an offset is UTC+3, as on the backend.</summary>
    private static long? ParseTime(string value)
    {
        var withZone = Zone.IsMatch(value) ? value : (value.Contains("T") || value.Contains(" ") ? value : value + "T00:00:00") + "+03:00";
        return DateTimeOffset.TryParse(withZone.Replace(' ', 'T'), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t.ToUnixTimeSeconds() : null;
    }

    private static Reply ListOrders(MockState state, MockRequest req)
    {
        var errors = new Dictionary<string, string>();
        long? Bound(string key)
        {
            var v = QText(req, key);
            if (v == null) return null;
            var t = ParseTime(v);
            if (t == null) errors[key] = $"The {key} field must be a valid date.";
            return t;
        }
        var from = Bound("from");
        var to = Bound("to");
        if (errors.Count > 0) return Invalid(errors);
        var page = Math.Max(1, int.TryParse(QText(req, "page"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1);
        var all = state.Orders.Values
            .Where(o => (from == null || o.StartSeconds >= from) && (to == null || o.StartSeconds <= to))
            .OrderByDescending(o => o.Id)
            .ToList();
        var total = all.Count;
        var lastPage = Math.Max(1, (total + PerPage - 1) / PerPage);
        var data = all.Skip((page - 1) * PerPage).Take(PerPage).Select(o => (JsonNode?)BuyerOrderView(o)).ToArray();
        var path = Site + "v1/orders/buyer";
        string Url(int p) => $"{path}?page={p.ToString(CultureInfo.InvariantCulture)}";
        var links = new JsonArray
        {
            new JsonObject { ["url"] = page > 1 ? Url(page - 1) : null, ["label"] = "&laquo; Previous", ["page"] = page > 1 ? page - 1 : null, ["active"] = false },
        };
        for (var i = 1; i <= lastPage; i++) links.Add(new JsonObject { ["url"] = Url(i), ["label"] = i.ToString(CultureInfo.InvariantCulture), ["page"] = i, ["active"] = i == page });
        links.Add(new JsonObject { ["url"] = page < lastPage ? Url(page + 1) : null, ["label"] = "Next &raquo;", ["page"] = page < lastPage ? page + 1 : null, ["active"] = false });
        return Ok(new JsonObject
        {
            ["data"] = new JsonArray(data),
            ["links"] = new JsonObject
            {
                ["first"] = Url(1),
                ["last"] = Url(lastPage),
                ["prev"] = page > 1 ? Url(page - 1) : null,
                ["next"] = page < lastPage ? Url(page + 1) : null,
            },
            ["meta"] = new JsonObject
            {
                ["current_page"] = page,
                ["from"] = data.Length > 0 ? (page - 1) * PerPage + 1 : null,
                ["last_page"] = lastPage,
                ["links"] = links,
                ["path"] = path,
                ["per_page"] = PerPage,
                ["to"] = data.Length > 0 ? (page - 1) * PerPage + data.Length : null,
                ["total"] = total,
            },
        });
    }

    private static Reply UpdateOrder(MockState state, MockRequest req, MockOrder o)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        UpdateFreqs(o, body, errors);
        var prolong = Field(body, "prolong_period", out var hasProlong);
        if (prolong != null && IntIn(prolong, o.Periods.Select(x => (long)x)) == null) errors["prolong_period"] = "The selected renewal period is not available.";
        if (errors.Count > 0) return Invalid(errors);
        if (!state.Active(o)) return Fail(400, "Proxy expired.");
        ApplyFreqs(state, o, body);
        if (hasProlong) o.ProlongPeriod = prolong == null ? null : (int?)Int(prolong);
        return Data(OrderView(o));
    }

    private static Reply RotateOrder(MockState state, MockOrder o)
    {
        if (!state.Active(o)) return Fail(400, "Order is not on sale");
        var wait = Cooldown(state, o.RotatedByOrderAt, 60);
        if (wait != null) return wait;
        o.RotatedByOrderAt = state.Now;
        return Ok(new JsonObject { ["rotate_ip_available_in"] = 60 }, 202);
    }

    private static Reply ChangeProtocol(MockState state, MockRequest req, MockOrder o)
    {
        var to = Field(BodyOf(req), "protocol");
        if (to == null) return Invalid("protocol", "The protocol field is required.");
        var text = Str(to);
        if ((text != "http" && text != "socks5") || text == o.Protocol) return Invalid("protocol", "The selected protocol is invalid.");
        if (!state.Active(o) || !o.Protocols.Contains(text) || o.ProtocolChanges >= 2) return Fail(400, "Protocol change is not available.");
        var changes = new JsonObject
        {
            ["protocol"] = new JsonObject { ["from"] = o.Protocol, ["to"] = text },
            ["port"] = new JsonObject { ["from"] = o.Port, ["to"] = o.Port + 10_000 },
        };
        o.Protocol = text!;
        o.Port += 10_000;
        o.ProtocolChanges++;
        o.UpdatedSeconds = state.Now;
        var id = state.NextId();
        return Data(new JsonObject
        {
            ["id"] = id,
            ["order_id"] = o.Id,
            ["changes"] = changes,
            ["created_at"] = MockState.Iso(state.Now),
            ["updated_at"] = MockState.Iso(state.Now),
        }, 201);
    }

    private static JsonObject RecoveryView(long id, (long OrderId, bool ReplaceAllowed, long At) r) => new JsonObject
    {
        ["id"] = id,
        ["order_id"] = r.OrderId,
        ["replace_allowed"] = r.ReplaceAllowed,
        ["state"] = "postcheck",
        ["precheck"] = false,
        ["reboot"] = "success",
        ["postcheck"] = true,
        ["replace"] = null,
        ["replace_changes"] = null,
        // The mock recovers at once: the reboot helps.
        ["status"] = "success",
        ["ticket_id"] = null,
        ["available_in"] = 0,
        ["created_at"] = MockState.Iso(r.At),
        ["updated_at"] = MockState.Iso(r.At),
    };

    private static Reply Recover(MockState state, MockRequest req, MockOrder o)
    {
        var allowed = Field(BodyOf(req), "replace_allowed");
        if (allowed == null) return Invalid("replace_allowed", "The replace allowed field is required.");
        var kind = Kind(allowed);
        if (kind != JsonValueKind.True && kind != JsonValueKind.False) return Invalid("replace_allowed", "The replace allowed field must be true or false.");
        if (o.Type != "private") return Fail(400, "Recovery is not supported.");
        if (!state.Active(o)) return Fail(400, "Order is not on sale");
        var id = state.NextId();
        var r = (o.Id, kind == JsonValueKind.True, state.Now);
        state.Recoveries[id] = r;
        return Data(RecoveryView(id, r), 201);
    }

    private static Reply Recovery(MockState state, long id) =>
        state.Recoveries.TryGetValue(id, out var r) ? Data(RecoveryView(id, r)) : NotFound("ProxyRecovery");

    private static Reply FeedbackHandler(MockState state, MockRequest req, MockOrder o)
    {
        var body = BodyOf(req);
        var errors = new Dictionary<string, string>();
        bool? rating = null;
        var ratingNode = Field(body, "rating", out var hasRating);
        if (hasRating)
        {
            var raw = Kind(ratingNode) == JsonValueKind.String ? Str(ratingNode) : ratingNode?.ToJsonString();
            if (raw == "true" || raw == "1") rating = true;
            else if (raw == "false" || raw == "0") rating = false;
            else errors["rating"] = "The rating field must be true or false.";
        }
        var reviewNode = Field(body, "review", out var hasReview);
        var review = Str(reviewNode);
        if (hasReview && (review == null || review.Length < 4 || review.Length > 255)) errors["review"] = "The review field must be between 4 and 255 characters.";
        if (errors.Count > 0) return Invalid(errors);
        var existed = state.Feedback.TryGetValue(o.Id, out var fb);
        fb ??= new FeedbackState { Id = state.NextId(), CreatedAt = state.Now };
        if (rating != null) fb.Rating = rating;
        if (hasReview) fb.Review = review;
        fb.UpdatedAt = state.Now;
        state.Feedback[o.Id] = fb;
        return Data(new JsonObject
        {
            ["id"] = fb.Id,
            ["order_id"] = o.Id,
            ["rating"] = fb.Rating,
            ["review"] = fb.Review,
            ["created_at"] = MockState.Iso(fb.CreatedAt),
            ["updated_at"] = MockState.Iso(fb.UpdatedAt),
        }, existed ? 200 : 201);
    }

    private static Reply Credentials(MockState state, MockOrder o) =>
        state.Active(o)
            ? Data(new JsonObject { ["protocol"] = o.Protocol, ["host"] = o.Host, ["port"] = o.Port, ["login"] = o.Login, ["password"] = o.Password })
            : Fail(400, "Order is not on sale");

    private static Reply ExternalIp(MockState state, MockOrder o) =>
        state.Active(o) ? Ok(new JsonObject { ["ip"] = "192.0.2." + (o.Id % 256).ToString(CultureInfo.InvariantCulture) }) : Fail(400, "Order is not on sale");

    private static Reply VpnConfig(MockState state, MockOrder o) =>
        state.Active(o)
            ? new Reply(200, null, $"client\ndev tun\nproto udp\nremote {o.Host} 1194\nauth-user-pass\n", new Dictionary<string, string>
            {
                ["Content-Type"] = "text/plain; charset=UTF-8",
                ["Content-Disposition"] = "attachment; filename=\"config.ovpn\"",
            })
            : Fail(400, "Order is not on sale");

    // ----- account -----

    private static Reply Payment(MockState state)
    {
        var spent = state.Orders.Values.Sum(o => o.PriceCents);
        return Data(new JsonObject
        {
            ["payment"] = new JsonObject
            {
                ["id"] = MockState.UserId,
                ["id_user"] = MockState.UserId,
                ["spent"] = spent / 100m,
                ["income_usd"] = 0,
                ["income_now"] = 0,
                ["created_at"] = MockState.Iso(state.Now),
                ["updated_at"] = MockState.Iso(state.Now),
                ["balance"] = state.Balance / 100m,
            },
            ["bonus"] = null,
        });
    }

    private static Reply CheckBalance(MockState state, MockRequest req)
    {
        var errors = new Dictionary<string, string>();
        var cents = Price(Q(req, "price"), errors);
        var countRaw = Q(req, "count");
        var count = IntIn(countRaw, Counts1To10);
        if (countRaw == null) errors["count"] = "The count field is required.";
        else if (count == null) errors["count"] = "The count field must be between 1 and 10.";
        if (errors.Count > 0) return Invalid(errors);
        var total = cents * count!.Value;
        var available = Math.Max(state.Balance, 0);
        var enough = state.Balance >= total;
        var usage = enough ? total : available;
        return Data(new JsonObject
        {
            ["enough"] = enough,
            ["lack"] = MockState.FromCents(enough ? 0 : total - available),
            ["bonus_usage"] = "0.00",
            ["bonus_left"] = "0.00",
            ["bonus_credit"] = "0.00",
            ["balance_usage"] = MockState.FromCents(usage),
            ["balance_left"] = MockState.FromCents(state.Balance - usage),
        });
    }

    // ----- routing -----

    /// <summary>Wraps a handler of one order: 404 for an unknown id.</summary>
    private static Func<MockState, MockRequest, long, Reply> WithOrder(Func<MockState, MockRequest, MockOrder, Reply> handler) =>
        (state, req, id) => state.Orders.TryGetValue(id, out var o) ? handler(state, req, o) : NotFound();

    private static readonly string[] Get = { "GET" };
    private static readonly string[] Post = { "POST" };
    private static readonly string[] Put = { "PUT" };

    internal static readonly Route[] Routes =
    {
        // Client API
        new Route(Get, @"client/v1/balance", (s, _, _) => Ok(new JsonObject { ["balance"] = MockState.FromCents(s.Balance) })),
        new Route(Get, @"client/v1/filters", (s, r, _) => Filters(s, r)),
        new Route(Get, @"client/v1/tariffs", (s, r, _) => Tariffs(s, r)),
        new Route(Post, @"client/v1/order", (s, r, _) => Order(s, r)),
        new Route(Get, @"client/v1/proxies", (s, r, _) => Proxies(s, r)),
        new Route(Get, @"client/v1/proxies/([0-9]+)", WithOrder((_, _, o) => Ok(ProxyView(o)))),
        new Route(Put, @"client/v1/proxies/([0-9]+)", WithOrder(UpdateProxy)),
        new Route(Post, @"client/v1/proxies/([0-9]+)/rotate-city", WithOrder((s, _, o) => RotateCity(s, o))),
        new Route(Get, @"client/v1/proxies/([0-9]+)/fingerprint-profiles", WithOrder((_, _, o) => FingerprintProfiles(o))),
        new Route(Put, @"client/v1/proxies/([0-9]+)/fingerprint", WithOrder(SetFingerprint)),
        new Route(new[] { "GET", "POST", "PUT" }, @"client/v1/rotate", (s, r, _) => RotateByToken(s, r), isPublic: true),

        // api/v1: sale
        new Route(Get, @"v1/sale/catalog", (s, _, _) => Catalog(s), isPublic: true),
        new Route(Get, @"v1/sale/countries", (s, _, _) => Data(Strings(s.Offers.Select(o => o.Country).Distinct().OrderBy(c => c, StringComparer.Ordinal))), isPublic: true),
        new Route(Get, @"v1/sale/pools", (s, r, _) => Pools(s, r)),
        new Route(Get, @"v1/sale/offer", (s, r, _) => OfferHandler(s, r)),
        new Route(Post, @"v1/sale/order", (s, r, _) => SaleOrder(s, r)),
        new Route(Post, @"v1/sale/batchOrder", (s, r, _) => BatchOrder(s, r)),
        new Route(Post, @"v1/sale/order/subscriptions", (s, r, _) => Subscribe(s, r)),
        new Route(Get, @"v1/deferred-orders", (s, r, _) => DeferredOrders(s, r)),
        new Route(Post, @"v1/deferred-orders", (s, r, _) => CreateDeferredOrder(s, r)),

        // api/v1: orders
        new Route(Get, @"v1/orders/buyer", (s, r, _) => ListOrders(s, r)),
        new Route(Put, @"v1/orders/([0-9]+)", WithOrder(UpdateOrder)),
        new Route(Post, @"v1/orders/([0-9]+)/rotate", WithOrder((s, _, o) => RotateOrder(s, o))),
        new Route(Get, @"v1/orders/([0-9]+)/credentials", WithOrder((s, _, o) => Credentials(s, o))),
        new Route(Get, @"v1/orders/([0-9]+)/external-ip", WithOrder((s, _, o) => ExternalIp(s, o))),
        new Route(Get, @"v1/orders/([0-9]+)/vpn-config", WithOrder((s, _, o) => VpnConfig(s, o))),
        new Route(Post, @"v1/orders/([0-9]+)/protocol-change", WithOrder(ChangeProtocol)),
        new Route(Post, @"v1/orders/([0-9]+)/recover", WithOrder(Recover)),
        new Route(Get, @"v1/proxy-recoveries/([0-9]+)", (s, _, id) => Recovery(s, id)),
        new Route(Post, @"v1/orders/([0-9]+)/feedback", WithOrder(FeedbackHandler)),

        // api/v1: account
        new Route(Get, @"v1/user/payment", (s, _, _) => Payment(s)),
        new Route(Get, @"v1/user/payment/check-balance", (s, r, _) => CheckBalance(s, r)),
        new Route(Get, @"v1/config/periods", (_, _, _) => Data(new JsonArray(MockState.AllPeriods.Select(p => (JsonNode?)p).ToArray()))),
        new Route(Get, @"v1/config/fee", (_, _, _) => Data(new JsonObject { ["percent"] = FeePercent, ["min"] = MockState.FromCents(MinCents) })),
    };

    /// <summary>Default body of a status queued by <see cref="MockOnlineProxy.FailNext"/> without a body.</summary>
    internal static JsonNode DefaultBody(int status)
    {
        if (status == 422) return new JsonObject { ["message"] = "The given data was invalid.", ["errors"] = new JsonObject() };
        if (status >= 200 && status < 300) return new JsonObject();
        var message = status switch
        {
            400 => "Bad Request",
            401 => "Unauthenticated.",
            403 => "This action is unauthorized.",
            404 => "Order not found.",
            429 => "Too Many Attempts.",
            456 => "Banned",
            500 => "Server Error",
            _ => "Error",
        };
        return new JsonObject { ["message"] = message };
    }
}
