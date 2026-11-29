using System.Globalization;
using Vocabula.Resources;

namespace Vocabula.Ai;

/// <summary>
/// What the person pays a service for a model, per million tokens, as they set it in Settings › Assistant (#16).  The
/// services report the tokens a request used but not its cost, so vocabula only multiplies.  Cached input is input read
/// from the service's cache, which Anthropic and OpenAI charge less for; without its own price it costs as input.
/// </summary>
public sealed class ModelPrice
{
    public decimal? Input { get; set; }
    public decimal? Output { get; set; }
    public decimal? CachedInput { get; set; }

    /// <summary>Whether input and output both have a price, which a cost needs.</summary>
    public bool IsSet => Input is not null && Output is not null;
}

/// <summary>Tokens used by one request or many: input at full price, read from the cache, written to it, and output.</summary>
public readonly record struct TokenUsage(long Input, long CacheRead, long CacheWrite, long Output)
{
    public static TokenUsage Of(ChatReply reply) => new(reply.InputTokens, reply.CacheRead, reply.CacheWrite, reply.OutputTokens);

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) =>
        new(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output);

    /// <summary>Every input token, however it was charged.</summary>
    public long AllInput => Input + CacheRead + CacheWrite;

    public bool IsEmpty => AllInput == 0 && Output == 0;
}

/// <summary>
/// Tokens and what they cost, added up as requests come back: whether any request had a price, and whether any hosted
/// request had none.  A request to a model on this computer costs nothing and needs no price.
/// </summary>
public sealed class CostTally
{
    public TokenUsage Usage { get; private set; }

    /// <summary>The cost of the requests that had a price.</summary>
    public decimal Cost { get; private set; }

    /// <summary>Some request had a price, so there is a cost to show.</summary>
    public bool Priced { get; private set; }

    /// <summary>Some request to a hosted model had no price, so <see cref="Cost"/> is less than the whole.</summary>
    public bool Unpriced { get; private set; }

    /// <summary>Adds a request: its tokens and its cost (<see cref="TokenCost.Of"/>; null where its model had no price).</summary>
    public void Add(TokenUsage usage, decimal? cost, bool local)
    {
        Usage += usage;
        if (local || usage.IsEmpty) return;
        if (cost is { } c)
        {
            Cost += c;
            Priced = true;
        }
        else
        {
            Unpriced = true;
        }
    }

    public void Restore(TokenUsage usage, decimal cost, bool priced, bool unpriced)
    {
        Usage = usage;
        Cost = cost;
        Priced = priced;
        Unpriced = unpriced;
    }

    public void Clear() => Restore(default, 0, false, false);
}

/// <summary>Working out and showing costs (#16).</summary>
public static class TokenCost
{
    /// <summary>
    /// What tokens cost at a price: input and tokens written to the cache at the input price, tokens read from it at the
    /// cached price (or the input price), output at the output price.  Null where the price isn't set.  Anthropic charges
    /// a little more for writing to its cache; that difference isn't counted.
    /// </summary>
    public static decimal? Of(TokenUsage usage, ModelPrice? price)
    {
        if (price is not { IsSet: true }) return null;
        const decimal million = 1_000_000m;
        return (usage.Input + usage.CacheWrite) * price.Input!.Value / million
            + usage.CacheRead * (price.CachedInput ?? price.Input!.Value) / million
            + usage.Output * price.Output!.Value / million;
    }

    /// <summary>An amount with the currency the person set: four decimal places below 1, two above.</summary>
    public static string Amount(decimal amount, string currency)
    {
        var number = amount.ToString(Math.Abs(amount) < 1 ? "N4" : "N2", CultureInfo.CurrentCulture);
        return currency.Trim().Length == 0 ? number : string.Format(CultureInfo.CurrentCulture, Strings.Cost_Amount, number, currency.Trim());
    }

    /// <summary>
    /// One line for a tally: the tokens in and out, and the cost where a request had a price ("at least" when some
    /// hosted requests had none); empty when nothing has been used.
    /// </summary>
    public static string Line(CostTally tally, string currency)
    {
        if (tally.Usage.IsEmpty) return string.Empty;
        var tokens = string.Format(CultureInfo.CurrentCulture, Strings.Cost_Tokens, tally.Usage.AllInput, tally.Usage.Output);
        if (!tally.Priced) return tokens;
        var cost = Amount(tally.Cost, currency);
        return string.Format(CultureInfo.CurrentCulture, tally.Unpriced ? Strings.Cost_LineAtLeast : Strings.Cost_Line, tokens, cost);
    }
}
