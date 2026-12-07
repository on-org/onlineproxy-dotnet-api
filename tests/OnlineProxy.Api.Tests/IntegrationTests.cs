using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary>
/// Opt-in integration test against a LOCAL backend, read-only calls only (nothing is bought). Skipped unless both are set:
/// <c>ONLINEPROXY_IT_BASE=https://onlineproxy.test/api/</c> and <c>ONLINEPROXY_IT_KEY=&lt;token&gt;</c>.
/// </summary>
public class IntegrationTests
{
    private static readonly string? Base = Environment.GetEnvironmentVariable("ONLINEPROXY_IT_BASE");
    private static readonly string? Key = Environment.GetEnvironmentVariable("ONLINEPROXY_IT_KEY");
    private static readonly bool Enabled = !string.IsNullOrEmpty(Base) && !string.IsNullOrEmpty(Key);

    /// <summary>Test-only transport: local backends use a self-signed certificate. Not part of the SDK API.</summary>
    private static readonly Lazy<HttpClient> Insecure = new Lazy<HttpClient>(() =>
    {
        var host = new Uri(Base!).Host;
        if (!(host == "localhost" || host == "127.0.0.1" || host.EndsWith(".test", StringComparison.Ordinal) || host.EndsWith(".localhost", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("refusing non-local integration host " + host);
        }
        var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };
        return new HttpClient(handler);
    });

    private static OnlineProxyClient Client(string? key = null) =>
        new OnlineProxyClient(new OnlineProxyClientOptions { ApiKey = key ?? Key, BaseUrl = Base, Transport = new HttpClientTransport(Insecure.Value) });

    private static void Require() => Assert.SkipUnless(Enabled, "set ONLINEPROXY_IT_BASE and ONLINEPROXY_IT_KEY to run");

    [Fact]
    public async Task ReadOnlyCalls()
    {
        Require();
        var client = Client();

        Assert.NotNull((await client.Client.BalanceAsync()).Value);
        Assert.NotNull((await client.Client.FiltersAsync()).GeoCountry);
        Assert.NotNull(await client.Client.TariffsAsync());
        Assert.NotNull(await client.Client.ProxiesAsync());
        Assert.NotNull(await client.Client.ProxiesAsync(expired: true));

        Assert.NotNull(await client.Sale.CatalogAsync());
        Assert.NotNull(await client.Sale.CountriesAsync());
        Assert.NotNull(await client.Sale.PoolsAsync());
        Assert.NotNull(await client.Sale.DeferredOrdersAsync());

        Assert.True((await client.Orders.ListAsync()).Meta.CurrentPage >= 1);
        Assert.NotNull(await client.Account.PaymentAsync());
        Assert.NotNull(await client.Account.PeriodsAsync());
        Assert.NotNull((await client.Account.FeeAsync()).Min);
    }

    [Fact]
    public async Task WrongTokenIsAuthException()
    {
        Require();
        await Assert.ThrowsAsync<AuthException>(() => Client("wrong-token").Client.BalanceAsync());
    }
}
