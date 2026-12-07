using System.Threading.Tasks;

namespace OnlineProxy.Api.Tests;

/// <summary><c>client.Account</c> through a fake transport with the captures as answers.</summary>
public class AccountTests
{
    [Fact]
    public async Task PaymentGetsUserPaymentAmountsAreNumbersBonusMayBeNull()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_user_payment_200"));
        var balances = await client.Account.PaymentAsync();
        Fake.Same(Fake.Data("get_api_v1_user_payment_200"), balances);
        Assert.Equal((97.5m, 2.5m, 0m), (balances.Payment!.Balance, balances.Payment.Spent, balances.Payment.IncomeUsd));
        Assert.Null(balances.Bonus);
        Assert.Equal("v1/user/payment", Fake.Path(fake.Last));
    }

    [Fact]
    public async Task CheckBalanceGetsCheckBalanceWithPriceAndCount()
    {
        var (client, fake) = Fake.Client(
            Reply.Fixture("get_api_v1_user_payment_check-balance_200"),
            Reply.Fixture("get_api_v1_user_payment_check-balance_422", 422));
        var check = await client.Account.CheckBalanceAsync("1.00", 1);
        Fake.Same(Fake.Data("get_api_v1_user_payment_check-balance_200"), check);
        Assert.Equal((true, "0.00", "96.50"), (check.Enough, check.Lack, check.BalanceLeft));
        Assert.Equal("v1/user/payment/check-balance", Fake.Path(fake.Calls[0]));
        Assert.Equal(new[] { ("price", "1.00"), ("count", "1") }, Fake.Query(fake.Calls[0]));
        var e = await Assert.ThrowsAsync<ValidationException>(() => client.Account.CheckBalanceAsync("", 0));
        Assert.Equal(new[] { "The count field is required." }, e.Errors["count"]);
    }

    [Fact]
    public async Task PeriodsGetsConfigPeriodsUnwrapped()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_config_periods_200"));
        Assert.Equal(new[] { 1, 7, 14 }, await client.Account.PeriodsAsync());
        Assert.Equal("v1/config/periods", Fake.Path(fake.Last));
    }

    [Fact]
    public async Task FeeGetsConfigFeePercentANumberMinAString()
    {
        var (client, fake) = Fake.Client(Reply.Fixture("get_api_v1_config_fee_200"));
        var fee = await client.Account.FeeAsync();
        Fake.Same(Fake.Data("get_api_v1_config_fee_200"), fee);
        Assert.Equal((30m, "0.30"), (fee.Percent, fee.Min));
        Assert.Equal("v1/config/fee", Fake.Path(fake.Last));
    }
}
