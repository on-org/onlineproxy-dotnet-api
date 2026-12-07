using System.Linq;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary><c>client.Sale</c> through a fake transport with the captures as answers.</summary>
public class SaleTests
{
    private const string SaleFilters = """{"geo_country":["DE"],"geo_region":[],"geo_city":[],"geo_operator":[],"type":["private"],"protocol":[],"city_rotation":false}""";

    private static string OrderJson => Fake.Data("put_api_v1_orders_order_flow_200");

    [Fact]
    public async Task CatalogGetsWithoutABearerNoDataWrapper()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_sale_catalog_anon_200"));
        var catalog = await client.Sale.CatalogAsync();
        Fake.Same(Fake.Fixture("get_api_v1_sale_catalog_anon_200"), catalog);
        Assert.Equal(new[] { 1, 7, 30 }, catalog[0].Periods.Select(p => p.Period));
        Assert.Equal("v1/sale/catalog", Fake.Path(fake.Last));
        Assert.False(fake.Last.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task CountriesGetsWithoutATokenUnwrapped()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_sale_countries_anon_200"));
        Assert.Equal(new[] { "AD", "AE", "AF" }, await client.Sale.CountriesAsync());
        Assert.Equal("v1/sale/countries", Fake.Path(fake.Last));
        Assert.False(fake.Last.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task PoolsGetsWithFiltersPeriodAndCityRotation()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_sale_pools_200"));
        var pools = await client.Sale.PoolsAsync(new ProxyFilter { Type = new[] { "shared", "private" } }, period: 1, cityRotation: true);
        Fake.Same(Fake.Data("get_api_v1_sale_pools_200"), pools);
        Fake.Same("""{"filters":{"geo_country":"US","type":"private"},"count":2,"price":"4.00","period":1}""", pools[2]);
        Assert.Equal("Bearer test-key", fake.Last.Headers["Authorization"]);
        Assert.Equal(new[] { ("type[]", "shared"), ("type[]", "private"), ("period", "1"), ("city_rotation", "1") }, Fake.Query(fake.Last));
    }

    [Fact]
    public async Task OfferGetsWithNestedFiltersAndASingleType()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_sale_offer_200"));
        var offer = await client.Sale.OfferAsync(new OfferFilter { Type = "shared", GeoCity = new[] { "Kyiv" } }, 7, "3.25", 1);
        Fake.Same(Fake.Fixture("get_api_v1_sale_offer_200"), offer);
        Assert.Equal(new[] { "Kyiv" }, offer.GeoCity);
        Assert.False(offer.Rotate!.Configurable);
        Assert.Equal(new[] { 3 }, offer.Rotate.Freq);
        Assert.False(offer.Vpn);
        Assert.Equal("v1/sale/offer", Fake.Path(fake.Last));
        Assert.Equal(
            new[] { ("filters[geo_city][]", "Kyiv"), ("filters[type]", "shared"), ("period", "7"), ("price", "3.25"), ("count", "1") },
            Fake.Query(fake.Last));
    }

    [Fact]
    public async Task OrderManyPostsSaleOrderUnwrappedOrder()
    {
        var data = $$"""{"data":{{OrderJson}}}""";
        var (client, fake) = Fake.Client(Reply.Json(data, 201), Reply.Json(data, 201));
        Fake.Same(OrderJson, await client.Sale.OrderManyAsync(1, "2.50", new OrderFilter { GeoCountry = new[] { "DE" } }));
        Assert.Equal(("POST", "v1/sale/order"), (fake.Calls[0].Method, Fake.Path(fake.Calls[0])));
        Assert.Equal("""{"filters":{"geo_country":["DE"]},"period":1,"price":"2.50"}""", Fake.Body(fake.Calls[0]));
        await client.Sale.OrderManyAsync(7, "1.00", new OrderFilter { Type = new[] { "private" } }, proxyId: 9, referrerShopId: "shop1");
        Assert.Equal("""{"filters":{"type":["private"]},"period":7,"price":"1.00","proxy_id":9,"referrer_shop_id":"shop1"}""", Fake.Body(fake.Calls[1]));
    }

    [Fact]
    public async Task BatchOrderPostsBatchOrder()
    {
        var batch = $$"""{"id":4,"user_id":1,"filters":{{SaleFilters}},"period":7,"price":"12.00","count":3,"status":"new","created_at":"x","updated_at":"x"}""";
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{batch}}}""", 201));
        Fake.Same(batch, await client.Sale.BatchOrderAsync(7, "12.00", 3, new OrderFilter { GeoCountry = new[] { "DE" } }));
        Assert.Equal("v1/sale/batchOrder", Fake.Path(fake.Last));
        Assert.Equal("""{"filters":{"geo_country":["DE"]},"period":7,"price":"12.00","count":3}""", Fake.Body(fake.Last));
    }

    [Fact]
    public async Task SubscribePostsSubscriptions()
    {
        var sub = $$"""{"id":2,"user_id":1,"email":"me@example.com","filters":{{SaleFilters}},"period":null,"check_at":null,"satisfied_at":null,"created_at":"x","updated_at":"x"}""";
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{sub}}}""", 201));
        Fake.Same(sub, await client.Sale.SubscribeAsync("me@example.com", new OrderFilter { GeoCountry = new[] { "DE" } }));
        Assert.Equal("v1/sale/order/subscriptions", Fake.Path(fake.Last));
        Assert.Equal("""{"filters":{"geo_country":["DE"]},"email":"me@example.com"}""", Fake.Body(fake.Last));
    }

    [Fact]
    public async Task DeferredOrdersGetsWithStatusAndRecent()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_deferred-orders_200"), Reply.Json("""{"data":[]}"""));
        Assert.Empty(await client.Sale.DeferredOrdersAsync());
        await client.Sale.DeferredOrdersAsync("pending", recent: true);
        Assert.Equal("v1/deferred-orders", Fake.Path(fake.Calls[0]));
        Assert.Empty(Fake.Query(fake.Calls[0]));
        Assert.Equal(new[] { ("status", "pending"), ("recent", "1") }, Fake.Query(fake.Calls[1]));
    }

    [Fact]
    public async Task CreateDeferredOrderPostsDeferredOrders()
    {
        var deferred = $$"""{"id":3,"user_id":1,"payment_order_id":null,"shop_user_id":null,"proxy_id":null,"filters":{{SaleFilters}},"period":1,"price":"2.50","test_allow_real":false,"status":"new","order_id":null,"created_at":"x","updated_at":"x"}""";
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{deferred}}}""", 201));
        Fake.Same(deferred, await client.Sale.CreateDeferredOrderAsync(1, "2.50"));
        Assert.Equal(("POST", "v1/deferred-orders"), (fake.Last.Method, Fake.Path(fake.Last)));
        Assert.Equal("""{"period":1,"price":"2.50"}""", Fake.Body(fake.Last));
    }
}
