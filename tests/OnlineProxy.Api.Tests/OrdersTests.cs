using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary><c>client.Orders</c> through a fake transport with the captures as answers.</summary>
public class OrdersTests
{
    private const string Recovery = """
        {"id":7,"order_id":3122,"replace_allowed":false,"state":"new","precheck":null,"reboot":null,"postcheck":null,
         "replace":null,"replace_changes":null,"status":null,"ticket_id":null,"available_in":0,
         "created_at":"2026-12-07T11:59:44.000000Z","updated_at":"2026-12-07T11:59:44.000000Z"}
        """;

    [Fact]
    public async Task ListGetsOrdersBuyerThePaginatorIsReturnedWhole()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_orders_buyer_200"), Reply.Fixture("get_api_v1_orders_buyer_200"));
        var page = await client.Orders.ListAsync();
        Fake.Same(Fake.Fixture("get_api_v1_orders_buyer_200"), page);
        Assert.Equal((3122L, 17836L), (page.Data[0].Id, page.Data[0].Proxy.Id));
        Assert.Null(page.Data[0].Cashback);
        Assert.Null(page.Links.Next);
        Assert.Equal("v1/orders/buyer", Fake.Path(fake.Calls[0]));
        await client.Orders.ListAsync("2026-12-01T00:00:00Z", "2026-12-31T00:00:00Z", 2);
        Assert.Empty(Fake.Query(fake.Calls[0]));
        Assert.Equal(new[] { ("from", "2026-12-01T00:00:00Z"), ("to", "2026-12-31T00:00:00Z"), ("page", "2") }, Fake.Query(fake.Calls[1]));
    }

    [Fact]
    public async Task UpdatePutsOrdersIdProlongPeriodNullIsSent()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("put_api_v1_orders_order_flow_200"), Reply.Fixture("put_api_v1_orders_order_flow_200"));
        var order = await client.Orders.UpdateAsync(3122, new UpdateOrderParams { RotateIpFreq = 5, RotateCityFreq = 0, ProlongPeriod = 7 });
        Fake.Same(Fake.Data("put_api_v1_orders_order_flow_200"), order);
        Assert.Equal(("PUT", "v1/orders/3122"), (fake.Calls[0].Method, Fake.Path(fake.Calls[0])));
        Assert.Equal("""{"rotate_ip_freq":5,"rotate_city_freq":0,"prolong_period":7}""", Fake.Body(fake.Calls[0]));
        await client.Orders.UpdateAsync(3122, new UpdateOrderParams { ProlongPeriod = null });
        Assert.Equal("""{"prolong_period":null}""", Fake.Body(fake.Calls[1]));
    }

    [Fact]
    public async Task RotatePostsRotateReturnsRotateIpAvailableIn()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("post_api_v1_orders_order_rotate_flow_202", 202));
        Assert.Equal(60, (await client.Orders.RotateAsync(3122)).RotateIpAvailableIn);
        Assert.Equal(("POST", "v1/orders/3122/rotate"), (fake.Last.Method, Fake.Path(fake.Last)));
    }

    [Fact]
    public async Task CredentialsGetsUnwrappedA404IsNotFoundException()
    {
        var (client, fake) = Fake.Client(
            Reply.Fixture("get_api_v1_orders_order_credentials_flow_200"),
            Reply.Fixture("get_api_v1_orders_order_credentials_404", 404));
        Fake.Same("""{"protocol":"socks5","host":"192.0.2.10","port":28630,"login":"user123","password":"pass123"}""", await client.Orders.CredentialsAsync(3122));
        Assert.Equal("v1/orders/3122/credentials", Fake.Path(fake.Calls[0]));
        await Assert.ThrowsAsync<NotFoundException>(() => client.Orders.CredentialsAsync(1));
    }

    [Fact]
    public async Task ExternalIpGetsExternalIp()
    {
        var (client, fake) = Fake.Client(Reply.Json("""{"ip":"203.0.113.10"}"""));
        Assert.Equal("203.0.113.10", (await client.Orders.ExternalIpAsync(3122)).Ip);
        Assert.Equal("v1/orders/3122/external-ip", Fake.Path(fake.Last));
    }

    [Fact]
    public async Task VpnConfigReturnsContentTypeFileNameAndBytes()
    {
        var (client, fake) = Fake.Client(Reply.Raw("client\ndev tun\n", 200, new Dictionary<string, string>
        {
            ["Content-Type"] = "text/plain; charset=UTF-8",
            ["Content-Disposition"] = "attachment; filename=\"config.ovpn\"",
        }));
        var file = await client.Orders.VpnConfigAsync(3122);
        Assert.Equal("v1/orders/3122/vpn-config", Fake.Path(fake.Last));
        Assert.Equal("application/json", fake.Last.Headers["Accept"]);
        Assert.Equal(("text/plain", "config.ovpn"), (file.ContentType, file.Filename));
        Assert.Equal("client\ndev tun\n", Encoding.UTF8.GetString(file.Bytes));
    }

    [Fact]
    public async Task VpnConfigAZipIsReturnedByteForByteAJsonErrorMapsAsUsual()
    {
        var zip = new byte[] { 0x50, 0x4b, 0x03, 0x04, 0xff, 0x00 };
        var (client, _) = Fake.Client(
            Reply.Raw(zip, 200, new Dictionary<string, string> { ["content-type"] = "application/zip", ["content-disposition"] = "attachment; filename=\"ovpn-config.zip\"" }),
            Reply.Fixture("get_api_v1_orders_order_vpn-config_404", 404));
        var file = await client.Orders.VpnConfigAsync(1);
        Assert.Equal(("application/zip", "ovpn-config.zip"), (file.ContentType, file.Filename));
        Assert.Equal(zip, file.Bytes);
        Assert.Equal("Order not found.", (await Assert.ThrowsAsync<NotFoundException>(() => client.Orders.VpnConfigAsync(2))).Message);
    }

    [Fact]
    public async Task ChangeProtocolPostsProtocolChange()
    {
        const string change = """{"id":1,"order_id":3122,"changes":{"protocol":{"from":"socks5","to":"http"}},"created_at":"x","updated_at":"x"}""";
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{change}}}""", 201));
        var result = await client.Orders.ChangeProtocolAsync(3122, "http");
        Assert.Equal(("socks5", "http"), (result.Changes.Protocol!.From, result.Changes.Protocol.To));
        Assert.Null(result.Changes.Port);
        Assert.Equal("v1/orders/3122/protocol-change", Fake.Path(fake.Last));
        Assert.Equal("""{"protocol":"http"}""", Fake.Body(fake.Last));
    }

    [Fact]
    public async Task RecoverPostsRecover()
    {
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{Recovery}}}""", 201));
        Fake.Same(Recovery, await client.Orders.RecoverAsync(3122, replaceAllowed: false));
        Assert.Equal("v1/orders/3122/recover", Fake.Path(fake.Last));
        Assert.Equal("""{"replace_allowed":false}""", Fake.Body(fake.Last));
    }

    [Fact]
    public async Task RecoveryGetsProxyRecoveriesIdAnEmptyReplaceChangesArrayReadsAsNoChanges()
    {
        var replaced = Recovery.Replace("\"replace_changes\":null", "\"replace_changes\":[]");
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{Recovery}}}"""), Reply.Json($$"""{"data":{{replaced}}}"""));
        Fake.Same(Recovery, await client.Orders.RecoveryAsync(7));
        Assert.Equal(("GET", "v1/proxy-recoveries/7"), (fake.Calls[0].Method, Fake.Path(fake.Calls[0])));
        var changes = (await client.Orders.RecoveryAsync(7)).ReplaceChanges!;
        Assert.Null(changes.Login);
        Assert.Null(changes.Port);
    }

    [Fact]
    public async Task FeedbackPostsFeedbackA422FromTheCapture()
    {
        const string fb = """{"id":1,"order_id":3122,"rating":true,"review":"Works fine","created_at":"x","updated_at":"x"}""";
        var (client, fake) = Fake.Client(Reply.Json($$"""{"data":{{fb}}}""", 201), Reply.Fixture("post_api_v1_orders_order_feedback_flow_422", 422));
        Fake.Same(fb, await client.Orders.FeedbackAsync(3122, rating: true, review: "Works fine"));
        Assert.Equal("v1/orders/3122/feedback", Fake.Path(fake.Calls[0]));
        Assert.Equal("""{"rating":true,"review":"Works fine"}""", Fake.Body(fake.Calls[0]));
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Orders.FeedbackAsync(3122));
        Assert.Equal(new[] { "The rating field must be true or false." }, e.Errors["rating"]);
        Assert.Equal("{}", Fake.Body(fake.Calls[1]));
    }
}
