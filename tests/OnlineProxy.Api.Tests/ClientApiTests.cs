using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary><c>client.Client</c> (Client API) through a fake transport with the captures as answers.</summary>
public class ClientApiTests
{
    private const string ProxyFixture = "get_api_client_v1_proxies_order_flow_200";

    [Fact]
    public async Task BalanceGetsClientV1BalanceMoneyStaysAString()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_client_v1_balance_200"));
        var balance = await client.Client.BalanceAsync();
        Assert.Equal("97.50", balance.Value);
        Fake.Same(Fake.Fixture("get_api_client_v1_balance_200"), balance);
        Assert.Equal("GET", fake.Last.Method);
        Assert.Equal("client/v1/balance", Fake.Path(fake.Last));
    }

    [Fact]
    public async Task FiltersListsSentAsObjectsWithNumericKeysBecomeListsInOrder()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_client_v1_filters_200"));
        var filters = await client.Client.FiltersAsync(new ProxyFilter { GeoCountry = new[] { "US", "DE" }, Type = new[] { "private" } });
        Assert.Equal("client/v1/filters", Fake.Path(fake.Last));
        Assert.Equal(new[] { ("geo_country[]", "US"), ("geo_country[]", "DE"), ("type[]", "private") }, Fake.Query(fake.Last));
        Fake.Same("""
            {
              "geo_country": ["US", "DE", "GB"],
              "geo_region": ["New York", "Land Berlin", "England"],
              "geo_city": [
                {"geo_city": "New York", "geo_country": "US"},
                {"geo_city": "Berlin", "geo_country": "DE"},
                {"geo_city": "London", "geo_country": "GB"}
              ],
              "geo_operator": [
                {"geo_operator": "Verizon", "geo_country": "US"},
                {"geo_operator": "Telekom", "geo_country": "DE"},
                {"geo_operator": "EE", "geo_country": "GB"}
              ],
              "type": ["private", "shared"],
              "protocol": ["http", "socks5"]
            }
            """, filters);
    }

    [Fact]
    public async Task FiltersPlainArraysAndNullItemsStayAsTheyAre()
    {
        const string json = """{"geo_country":["RU",null],"geo_region":[],"geo_city":[],"geo_operator":[],"type":["shared"],"protocol":["http"]}""";
        var (client, fake) = Fake.Client(Reply.Json(json));
        Fake.Same(json, await client.Client.FiltersAsync());
        Assert.Empty(Fake.Query(fake.Last));
    }

    [Fact]
    public async Task TariffsGetsClientV1TariffsWithFilters()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_client_v1_tariffs_200"));
        var tariffs = await client.Client.TariffsAsync(new ProxyFilter { GeoCountry = new[] { "UA" }, Protocol = new[] { "http", "socks5" } });
        Fake.Same(Fake.Fixture("get_api_client_v1_tariffs_200"), tariffs);
        Assert.Equal((7, "3.25"), (tariffs[1].Period, tariffs[1].Price));
        Assert.Equal(new[] { ("geo_country[]", "UA"), ("protocol[]", "http"), ("protocol[]", "socks5") }, Fake.Query(fake.Last));
    }

    [Fact]
    public async Task OrderPostsAJsonBodyEmptyFiltersOmitted()
    {
        var (client, fake) = Fake.Client(Reply.Fixture(ProxyFixture, 201), Reply.Fixture(ProxyFixture, 201));
        var proxy = await client.Client.OrderAsync(1, "2.50", new OrderFilter
        {
            GeoCountry = new[] { "DE" },
            GeoCity = Array.Empty<string>(),
            Type = new[] { "private" },
            CityRotation = false,
        });
        Fake.Same(Fake.Fixture(ProxyFixture), proxy);
        var call = fake.Calls[0];
        Assert.Equal(("POST", "client/v1/order", "application/json"), (call.Method, Fake.Path(call), call.Headers["Content-Type"]));
        Assert.Equal("""{"filters":{"geo_country":["DE"],"type":["private"],"city_rotation":false},"period":1,"price":"2.50"}""", Fake.Body(call));
        await client.Client.OrderAsync(7, "12.00");
        Assert.Equal("""{"period":7,"price":"12.00"}""", Fake.Body(fake.Calls[1]));
    }

    [Fact]
    public async Task ProxiesGetsClientV1ProxiesExpiredAs1Or0OmittedWhenUnset()
    {
        var (client, fake) = Fake.Client(
            Reply.Fixture("get_api_client_v1_proxies_flow_200"),
            Reply.Fixture("get_api_client_v1_proxies_200"),
            Reply.Json("[]"));
        var list = await client.Client.ProxiesAsync();
        Fake.Same(Fake.Fixture("get_api_client_v1_proxies_flow_200"), list);
        Assert.Equal((3122L, true), (list[0].Id, list[0].Private));
        Assert.Null(list[0].RotateIpFreqOptions);
        Assert.Empty(await client.Client.ProxiesAsync(expired: true));
        await client.Client.ProxiesAsync(expired: false);
        Assert.Equal(new[] { "", "expired=1", "expired=0" }, fake.Calls.Select(c => c.Url.Query.TrimStart('?')));
    }

    [Fact]
    public async Task ProxyGetsByIdA404IsNotFoundException()
    {
        var (client, fake) = Fake.Client(Reply.Fixture(ProxyFixture), Reply.Fixture("get_api_client_v1_proxies_order_404", 404));
        Fake.Same(Fake.Fixture(ProxyFixture), await client.Client.ProxyAsync(3122));
        Assert.Equal("client/v1/proxies/3122", Fake.Path(fake.Calls[0]));
        Assert.Equal("Order not found.", (await Assert.ThrowsAsync<NotFoundException>(() => client.Client.ProxyAsync(1))).Message);
    }

    [Fact]
    public async Task UpdateProxyPutsA422CarriesErrors()
    {
        var (client, fake) = Fake.Client(
            Reply.Fixture("put_api_client_v1_proxies_order_flow_200"),
            Reply.Fixture("put_api_client_v1_proxies_order_flow_422", 422));
        Assert.Equal(3122, (await client.Client.UpdateProxyAsync(3122, rotateIpFreq: 0, rotateCityFreq: 2)).Id);
        Assert.Equal("PUT", fake.Calls[0].Method);
        Assert.Equal("""{"rotate_ip_freq":0,"rotate_city_freq":2}""", Fake.Body(fake.Calls[0]));
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Client.UpdateProxyAsync(3122, rotateIpFreq: 61));
        Assert.Equal(new[] { "The rotate ip freq must not be greater than 60." }, e.Errors["rotate_ip_freq"]);
        Assert.Equal("""{"rotate_ip_freq":61}""", Fake.Body(fake.Calls[1]));
    }

    [Fact]
    public async Task RotateCityPostsRotateCity()
    {
        var (client, fake) = Fake.Client(Reply.Json("""{"message":"Proxy server within the city will be changed soon."}""", 202));
        await client.Client.RotateCityAsync(3122);
        Assert.Equal(("POST", "client/v1/proxies/3122/rotate-city"), (fake.Last.Method, Fake.Path(fake.Last)));
        Assert.Null(fake.Last.Body);
    }

    [Fact]
    public async Task FingerprintProfilesGetsProfilesASharedProxyIs400()
    {
        var (client, fake) = Fake.Client(
            Reply.Json("""{"profiles":["Windows 7","Linux"],"current":null}"""),
            Reply.Fixture("get_api_client_v1_proxies_order_fingerprint-profiles_flow_400", 400));
        Fake.Same("""{"profiles":["Windows 7","Linux"],"current":null}""", await client.Client.FingerprintProfilesAsync(5));
        Assert.Equal("client/v1/proxies/5/fingerprint-profiles", Fake.Path(fake.Calls[0]));
        var e = await Assert.ThrowsAsync<ApiException>(() => client.Client.FingerprintProfilesAsync(5));
        Assert.Equal((400, "Provider doesn't support fingerprint."), (e.Status, e.Message));
    }

    [Fact]
    public async Task SetFingerprintPutsTheValueOrNull()
    {
        var (client, fake) = Fake.Client(Reply.Empty(), Reply.Empty());
        await client.Client.SetFingerprintAsync(5, "Linux");
        await client.Client.SetFingerprintAsync(5, null);
        Assert.Equal(
            new[] { ("PUT", "client/v1/proxies/5/fingerprint", """{"fingerprint":"Linux"}"""), ("PUT", "client/v1/proxies/5/fingerprint", """{"fingerprint":null}""") },
            fake.Calls.Select(c => (c.Method, Fake.Path(c), Fake.Body(c)!)));
    }

    [Fact]
    public async Task RotateGetsRotateWithTheTokenWithoutABearerAcceptsTheRotateIpUrl()
    {
        var token = new string('x', 64);
        var (client, fake) = Fake.Client(
            Reply.Fixture("get_api_client_v1_rotate_flow_202", 202),
            Reply.Fixture("get_api_client_v1_rotate_flow_202", 202),
            Reply.Fixture("get_api_client_v1_rotate_anon_422", 422));
        await client.Client.RotateAsync(token);
        await client.Client.RotateAsync(JsonNode.Parse(Fake.Fixture(ProxyFixture))!["rotate_ip_url"]!.GetValue<string>());
        foreach (var call in fake.Calls)
        {
            Assert.Equal(("GET", "client/v1/rotate"), (call.Method, Fake.Path(call)));
            Assert.Equal(new[] { ("token", token) }, Fake.Query(call));
            Assert.False(call.Headers.ContainsKey("Authorization"));
        }
        Assert.Equal(422, (await Assert.ThrowsAsync<ValidationException>(() => client.Client.RotateAsync(""))).Status);
        Assert.Empty(Fake.Query(fake.Calls[2]));
    }
}
