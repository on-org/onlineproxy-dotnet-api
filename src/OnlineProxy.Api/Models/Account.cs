namespace OnlineProxy.Api;

/// <summary>Money balance record. Amounts are JSON numbers here (the API's exception), read as <see cref="decimal"/>.</summary>
public sealed class Payment
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>User id.</summary>
    public long IdUser { get; init; }

    /// <summary>Spent, USD.</summary>
    public decimal Spent { get; init; }

    /// <summary>Income, USD.</summary>
    public decimal IncomeUsd { get; init; }

    /// <summary>Current income, USD.</summary>
    public decimal IncomeNow { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? CreatedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? UpdatedAt { get; init; }

    /// <summary>Balance, USD.</summary>
    public decimal Balance { get; init; }
}

/// <summary>Bonus balance.</summary>
public sealed class Bonus
{
    /// <summary>Id.</summary>
    public long Id { get; init; }

    /// <summary>User id.</summary>
    public long UserId { get; init; }

    /// <summary>USD, a decimal string.</summary>
    public string Balance { get; init; } = "";

    /// <summary>ISO-8601 UTC.</summary>
    public string? CreatedAt { get; init; }

    /// <summary>ISO-8601 UTC.</summary>
    public string? UpdatedAt { get; init; }
}

/// <summary>Money and bonus balances.</summary>
public sealed class Balances
{
    /// <summary><c>null</c> if the user has no balance record.</summary>
    public Payment? Payment { get; init; }

    /// <summary><c>null</c> until the first bonus.</summary>
    public Bonus? Bonus { get; init; }
}

/// <summary>Whether the balances cover a purchase, and how it would be paid.</summary>
public sealed class BalanceCheck
{
    /// <summary>The balances are enough.</summary>
    public bool Enough { get; init; }

    /// <summary>Missing amount, USD.</summary>
    public string Lack { get; init; } = "";

    /// <summary>Paid from the bonus balance, USD.</summary>
    public string BonusUsage { get; init; } = "";

    /// <summary>Bonus balance left, USD.</summary>
    public string BonusLeft { get; init; } = "";

    /// <summary>Bonus credited, USD.</summary>
    public string BonusCredit { get; init; } = "";

    /// <summary>Paid from the money balance, USD.</summary>
    public string BalanceUsage { get; init; } = "";

    /// <summary>Money balance left, USD.</summary>
    public string BalanceLeft { get; init; } = "";
}

/// <summary>Service fee included in catalog prices.</summary>
public sealed class Fee
{
    /// <summary>Percent of the buyer price (a number).</summary>
    public decimal Percent { get; init; }

    /// <summary>Minimum fee and minimum price of one proxy, USD.</summary>
    public string Min { get; init; } = "";
}
