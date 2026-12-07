using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary>Client options, request encoding and response handling.</summary>
public class ClientTests
{
    private static readonly Reply Balance = Reply.Json("""{"balance":"1.00"}""");

    // ----- options and encoding -----

    [Fact]
    public void VersionMatchesTheProject()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OnlineProxy.Api.sln"))) dir = dir.Parent;
        var csproj = File.ReadAllText(Path.Combine(dir!.FullName, "src", "OnlineProxy.Api", "OnlineProxy.Api.csproj"));
        Assert.Equal(OnlineProxyClient.Version, Regex.Match(csproj, "<Version>(.*?)</Version>").Groups[1].Value);
    }

    [Fact]
    public async Task SendsTheTokenAsBearerAcceptAndUserAgentNoLangUnlessSet()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_client_v1_balance_200"));
        await client.Client.BalanceAsync();
        var call = fake.Last;
        Assert.Equal("Bearer test-key", call.Headers["Authorization"]);
        Assert.Equal("application/json", call.Headers["Accept"]);
        Assert.Equal("onlineproxy-dotnet-api/" + OnlineProxyClient.Version, call.Headers["User-Agent"]);
        Assert.False(call.Headers.ContainsKey("Content-Type"));
        Assert.Null(call.Body);
        Assert.Empty(Fake.Query(call));
    }

    [Fact]
    public async Task AppliesLangAndABaseUrlWithoutTrailingSlash()
    {
        var (client, fake) = Fake.Client(o =>
        {
            o.BaseUrl = "https://api.test/api";
            o.Lang = "ru";
        }, Balance);
        await client.Client.BalanceAsync();
        Assert.Equal("https://api.test/api/client/v1/balance", fake.Last.Url.GetLeftPart(UriPartial.Path));
        Assert.Equal(new[] { ("lang", "ru") }, Fake.Query(fake.Last));
    }

    [Fact]
    public async Task SendsNoAuthorizationHeaderWithoutAToken()
    {
        var (client, fake) = Fake.Client(o => o.ApiKey = null, Balance);
        await client.Client.BalanceAsync();
        Assert.False(fake.Last.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task UsesOnlineProxyIoByDefault()
    {
        var (client, fake) = Fake.Client(o => o.BaseUrl = null, Balance);
        await client.Client.BalanceAsync();
        Assert.Equal("https://onlineproxy.io/api/client/v1/balance", fake.Last.Url.AbsoluteUri);
    }

    [Fact]
    public void RejectsANonPositiveTimeout()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnlineProxyClient(new OnlineProxyClientOptions { Timeout = TimeSpan.Zero }));
    }

    [Fact]
    public async Task EncodesListsWithBracketsBooleansAs1Or0AndNestedFiltersOmittingEmptyValues()
    {
        var (client, fake) = Fake.Client(Reply.Json("""{"data":[]}"""), Reply.Fixture("get_api_v1_sale_offer_200"));
        await client.Sale.PoolsAsync(new ProxyFilter { GeoCountry = new[] { "US", "DE" }, Type = Array.Empty<string>(), Protocol = new[] { "http" } }, cityRotation: false);
        Assert.Equal(new[] { ("geo_country[]", "US"), ("geo_country[]", "DE"), ("protocol[]", "http"), ("city_rotation", "0") }, Fake.Query(fake.Calls[0]));
        await client.Sale.OfferAsync(new OfferFilter { Type = "shared", GeoCountry = new[] { "US" }, CityRotation = true }, 7, "1.50", 3);
        Assert.Equal(
            new[] { ("filters[geo_country][]", "US"), ("filters[city_rotation]", "1"), ("filters[type]", "shared"), ("period", "7"), ("price", "1.50"), ("count", "3") },
            Fake.Query(fake.Calls[1]));
    }

    [Fact]
    public async Task RejectsANonPositivePathIdBeforeSending()
    {
        var (client, fake) = Fake.Client();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Client.ProxyAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Orders.RotateAsync(-1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.Orders.VpnConfigAsync(0));
        Assert.Empty(fake.Calls);
    }

    // ----- response handling -----

    [Fact]
    public async Task Maps401ToAuthExceptionWithTheServerMessage()
    {
        var (client, _) = Fake.Client(Reply.Fixture("get_api_client_v1_balance_anon_401", 401));
        var e = await Assert.ThrowsAsync<AuthException>(() => client.Client.BalanceAsync());
        Assert.IsAssignableFrom<ApiException>(e);
        Assert.IsAssignableFrom<OnlineProxyException>(e);
        Assert.Equal((401, "Unauthenticated."), (e.Status, e.Message));
        Assert.Empty(e.Errors);
        Assert.Equal("""{"message":"Unauthenticated."}""", Fake.Compact(e.Body!.Value.GetRawText()));
    }

    [Fact]
    public async Task Maps403ToAuthException()
    {
        var (client, _) = Fake.Client(Reply.Json("""{"message":"This action is unauthorized."}""", 403));
        Assert.Equal(403, (await Assert.ThrowsAsync<AuthException>(() => client.Client.ProxyAsync(1))).Status);
    }

    [Fact]
    public async Task Maps404ToNotFoundException()
    {
        var (client, _) = Fake.Client(Reply.Fixture("get_api_v1_proxy-recoveries_proxy_recovery_404", 404));
        var e = await Assert.ThrowsAsync<NotFoundException>(() => client.Orders.RecoveryAsync(9));
        Assert.Equal((404, "ProxyRecovery not found."), (e.Status, e.Message));
    }

    [Fact]
    public async Task Maps422ToValidationExceptionWithErrors()
    {
        var (client, _) = Fake.Client(Reply.Fixture("get_api_v1_sale_offer_422", 422));
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Sale.OfferAsync(new OfferFilter { Type = "shared" }, 1, "1.00", 1));
        Assert.Equal(422, e.Status);
        Assert.Equal(new[] { "The filters.type field is required." }, e.Errors["filters.type"]);
        Assert.True(e.Errors.Count > 1);
    }

    [Fact]
    public async Task Maps429ToRateLimitExceptionWithRetryAfterNullWithoutTheHeader()
    {
        var (client, _) = Fake.Client(
            Reply.Fixture("post_api_client_v1_rotate_flow_429", 429, new Dictionary<string, string> { ["retry-after"] = "120" }),
            Reply.Json("""{"message":"The limit of 25 active subscriptions has been reached"}""", 429));
        var first = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.RotateAsync(new string('t', 64)));
        Assert.Equal((429, (int?)120, "Too many attempts. Try again in 120 seconds."), (first.Status, first.RetryAfter, first.Message));
        var second = await Assert.ThrowsAsync<RateLimitException>(() => client.Sale.SubscribeAsync("a@b.c"));
        Assert.Null(second.RetryAfter);
    }

    [Fact]
    public async Task Maps456ToBannedException()
    {
        var (client, _) = Fake.Client(Reply.Json("""{"message":"Banned"}""", 456));
        var e = await Assert.ThrowsAsync<BannedException>(() => client.Client.BalanceAsync());
        Assert.IsAssignableFrom<ApiException>(e);
        Assert.Equal((456, "Banned"), (e.Status, e.Message));
    }

    [Fact]
    public async Task Maps400And500ToApiExceptionABodyWithoutMessageGetsTheHttpReason()
    {
        var (client, _) = Fake.Client(Reply.Fixture("get_api_client_v1_rotate_anon_400", 400), Reply.Json("{}", 500));
        var first = await Assert.ThrowsAsync<ApiException>(() => client.Client.RotateAsync(new string('t', 64)));
        Assert.Equal(typeof(ApiException), first.GetType());
        Assert.Equal((400, "Proxy expired or doesn't exist."), (first.Status, first.Message));
        var second = await Assert.ThrowsAsync<ApiException>(() => client.Client.BalanceAsync());
        Assert.Equal((500, "Internal Server Error"), (second.Status, second.Message));
    }

    [Fact]
    public async Task BillingQuirkHttp200ErrorIsApiExceptionWithStatus200()
    {
        var (client, _) = Fake.Client(Reply.Json("""{"error":"Payment not found!"}"""), Reply.Json("""{"error":"WARNING_LOW_BALANCE"}"""));
        var e = await Assert.ThrowsAsync<ApiException>(() => client.Sale.OrderManyAsync(1, "1.00"));
        Assert.Equal(typeof(ApiException), e.GetType());
        Assert.Equal((200, "Payment not found!"), (e.Status, e.Message));
        Assert.Empty(e.Errors);
        Assert.Equal("""{"error":"Payment not found!"}""", Fake.Compact(e.Body!.Value.GetRawText()));
        var second = await Assert.ThrowsAsync<ApiException>(() => client.Account.CheckBalanceAsync("1.00", 1));
        Assert.Equal((200, "WARNING_LOW_BALANCE"), (second.Status, second.Message));
    }

    [Fact]
    public async Task ANonJsonBodyIsTransportExceptionWithStatusAndBodyExcerpt()
    {
        var html = "<html>" + new string('x', 600) + "</html>";
        var (client, _) = Fake.Client(Reply.Raw(html, 502), Reply.Raw("<html>ok</html>", 200));
        var e = await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync());
        Assert.Equal((int?)502, e.Status);
        Assert.Equal(html.Substring(0, 500), e.Body);
        Assert.Equal((int?)200, (await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync())).Status);
    }

    [Fact]
    public async Task AnUnexpectedShapeIsTransportException()
    {
        var (client, _) = Fake.Client(Reply.Json("""{"balance":{"nested":true}}"""), Reply.Json("[]"));
        await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync());
        await Assert.ThrowsAsync<TransportException>(() => client.Account.FeeAsync());
    }

    [Fact]
    public async Task ANetworkFailureIsTransportExceptionWithoutStatus()
    {
        var (client, _) = Fake.Client(Reply.Throw(new HttpRequestException("connection refused")));
        var e = await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync());
        Assert.Null(e.Status);
        Assert.Equal("Network error: connection refused", e.Message);
        Assert.IsType<HttpRequestException>(e.InnerException);
    }

    [Fact]
    public async Task TimeoutRaisesTransportException()
    {
        // The transport never answers on its own: only the client's timeout can end the request.
        var client = new OnlineProxyClient(new OnlineProxyClientOptions
        {
            ApiKey = "k",
            Timeout = TimeSpan.FromMilliseconds(1),
            Transport = new HangingTransport(),
        });
        var e = await Assert.ThrowsAsync<TransportException>(() => client.Client.BalanceAsync());
        Assert.Null(e.Status);
        Assert.Equal("Request timed out after 1 ms", e.Message);
    }

    [Fact]
    public async Task CallerCancellationIsNotATimeout()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = new OnlineProxyClient(new OnlineProxyClientOptions { ApiKey = "k", Transport = new HangingTransport() });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Client.BalanceAsync(cts.Token));
    }

    [Fact]
    public async Task A204IsNotParsed()
    {
        var (client, fake) = Fake.Client(Reply.Empty());
        await client.Client.SetFingerprintAsync(5, null);
        Assert.Equal("client/v1/proxies/5/fingerprint", Fake.Path(fake.Last));
    }

    [Fact]
    public async Task HttpClientTransportSendsHeadersAndJsonBodyAndReturnsHeadersAndBytes()
    {
        var handler = new RecordingHandler();
        var client = new OnlineProxyClient(new OnlineProxyClientOptions
        {
            ApiKey = "k",
            BaseUrl = "https://api.test/api/",
            Transport = new HttpClientTransport(new HttpClient(handler)),
        });
        var e = await Assert.ThrowsAsync<RateLimitException>(() => client.Client.UpdateProxyAsync(3, rotateIpFreq: 5));
        Assert.Equal((int?)7, e.RetryAfter);
        var request = handler.Request!;
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.Equal("https://api.test/api/client/v1/proxies/3", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer k", request.Headers.Authorization!.ToString());
        Assert.Equal("application/json", request.Headers.Accept.ToString());
        Assert.Equal("onlineproxy-dotnet-api/" + OnlineProxyClient.Version, request.Headers.UserAgent.ToString());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("""{"rotate_ip_freq":5}""", handler.Body);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        internal HttpRequestMessage? Request { get; private set; }

        internal string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync();
            var response = new HttpResponseMessage((System.Net.HttpStatusCode)429) { Content = new StringContent("""{"message":"Too Many Attempts."}""") };
            response.Headers.TryAddWithoutValidation("Retry-After", "7");
            return response;
        }
    }

    private sealed class HangingTransport : ITransport
    {
        public async Task<TransportResponse> SendAsync(TransportRequest request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("unreachable");
        }
    }
}
