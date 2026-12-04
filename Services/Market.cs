using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The market: steel, oil and uranium bought and sold for gold. A player trades once
/// they have bought the Market civic upgrade (Player.HasMarket), by hand or by setting a
/// ceiling for a resource (Player.MarketCeiling), above which everything is sold at the
/// start of each of their turns.
///
/// Prices follow scarcity: how much of a resource has been found and is still unspent in
/// the world. That is every player's stockpile plus what the market itself holds
/// (Game.MarketPool), per player still in the game. A resource nobody has much of is
/// dear; one everybody is sitting on is nearly worthless. Selling moves goods from a
/// player to the market, which changes nobody's count of what exists, so a sale does not
/// move the price; building with a resource, and buying it out of the market to build
/// with, are what make it scarce. The market also sells a share of its stock on to the
/// wider world each round (Settle), so what is dumped on it does not sit there for ever.
///
/// Before this, steel and oil had nowhere to go: by the end of a played-out game every
/// player held over a thousand of each, and gold alone decided what could be built.
/// </summary>
public static class Market
{
    public static readonly ResourceType[] Traded = { ResourceType.Steel, ResourceType.Oil, ResourceType.Uranium };

    /// <summary>What the market pays in gold for one unit when the world holds a normal amount of it.</summary>
    public static double BaseValue(ResourceType resource) =>
        resource == ResourceType.Steel ? 0.5 : resource == ResourceType.Oil ? 0.75 : resource == ResourceType.Uranium ? 4.0 : 0;

    /// <summary>The stock per player at which a resource sells for exactly its base value.</summary>
    public static double NormalSupply(ResourceType resource) => resource == ResourceType.Uranium ? 4 : 40;

    /// <summary>A price never falls below this share of base value, nor rises above MostScarce times it.</summary>
    public const double LeastScarce = 0.1, MostScarce = 2.0;

    /// <summary>Buying costs this many times what selling pays: the market's cut.</summary>
    public const double BuySpread = 2.0;

    /// <summary>What the market holds of each traded resource when a game begins, so there is something to buy.</summary>
    public const int OpeningStock = 20;

    /// <summary>
    /// The share of the market's stock that is sold on to the wider world each round, and
    /// is gone. Without it everything ever sold stayed in the market for good: played out,
    /// the market held three to four thousand steel and oil by round 400, both prices sat
    /// on the floor from about round 150, and a mine's output was worth a twentieth of a
    /// gold. With it the stock settles at about ten rounds' worth of what is being sold,
    /// so a surplus keeps a price worth having.
    /// </summary>
    public const double SoldOnEachRound = 0.1;

    /// <summary>
    /// Once a round: the market sells part of its stock on. It never lets a resource it
    /// opened with fall below its opening stock, so there is always something to buy.
    /// </summary>
    public static void Settle(Game game)
    {
        foreach (ResourceType resource in Traded)
        {
            int held = game.MarketStock(resource);
            int floor = resource == ResourceType.Uranium ? 0 : OpeningStock;
            if (held <= floor) continue;
            int leaving = (int)Math.Ceiling((held - floor) * SoldOnEachRound);
            game.MarketPool[resource] = held - leaving;
        }
    }

    public static bool IsTraded(ResourceType resource) => Array.IndexOf(Traded, resource) >= 0;

    private static int Trading(Game game) => Math.Max(1, game.Players.Count(p => p.Structures.Count > 0 || p.Units.Count > 0));

    /// <summary>What exists and is unspent, per player still in the game: stockpiles and the market's own stock.</summary>
    public static double Supply(Game game, ResourceType resource) =>
        (game.Players.Sum(p => p.GetResource(resource)) + game.MarketStock(resource)) / (double)Trading(game);

    /// <summary>Gold the market pays for one unit now.</summary>
    public static double SellPrice(Game game, ResourceType resource)
    {
        if (!IsTraded(resource)) return 0;
        double normal = NormalSupply(resource);
        double scarcity = 2 * normal / (normal + Supply(game, resource));   // 2 when there is none, 1 at normal, towards 0 in a glut
        return BaseValue(resource) * Math.Clamp(scarcity, LeastScarce, MostScarce);
    }

    /// <summary>Gold the market asks for one unit now.</summary>
    public static double BuyPrice(Game game, ResourceType resource) => SellPrice(game, resource) * BuySpread;

    public static bool CanSell(Game game, Player player, ResourceType resource, int amount, out string reason)
    {
        reason = !player.HasMarket ? "You have no Market. It is a civic upgrade."
               : !IsTraded(resource) ? "The market does not deal in that."
               : amount <= 0 ? "Nothing to sell."
               : player.GetResource(resource) < amount ? $"You have only {player.GetResource(resource)}."
               : null;
        return reason == null;
    }

    /// <summary>
    /// Sells from the player's stockpile into the market. Gold comes in fractions (half a
    /// gold for a unit of steel) and is banked through the player's income accumulator, so
    /// small sales add up and nothing is rounded away. Returns the gold the sale was worth.
    /// </summary>
    public static double Sell(Game game, Player player, ResourceType resource, int amount)
    {
        if (!CanSell(game, player, resource, amount, out _)) return 0;
        double value = SellPrice(game, resource) * amount;
        player.AddResource(resource, -amount);
        game.MarketPool[resource] = game.MarketStock(resource) + amount;

        double banked = (player.ResourceAccumulators.TryGetValue(ResourceType.Gold, out double carried) ? carried : 0) + value;
        int whole = (int)Math.Floor(banked + 1e-9);
        player.ResourceAccumulators[ResourceType.Gold] = banked - whole;
        if (whole > 0) player.AddResource(ResourceType.Gold, whole);
        return value;
    }

    /// <summary>What buying this many costs: whole gold, rounded up, since a stockpile holds no fractions.</summary>
    public static int CostToBuy(Game game, ResourceType resource, int amount) =>
        (int)Math.Ceiling(BuyPrice(game, resource) * amount - 1e-9);

    public static bool CanBuy(Game game, Player player, ResourceType resource, int amount, out string reason)
    {
        reason = !player.HasMarket ? "You have no Market. It is a civic upgrade."
               : !IsTraded(resource) ? "The market does not deal in that."
               : amount <= 0 ? "Nothing to buy."
               : game.MarketStock(resource) < amount ? $"The market holds only {game.MarketStock(resource)}. It has what players have sold to it."
               : player.Gold < CostToBuy(game, resource, amount) ? $"That costs {CostToBuy(game, resource, amount)} gold; you have {player.Gold}."
               : null;
        return reason == null;
    }

    public static bool Buy(Game game, Player player, ResourceType resource, int amount)
    {
        if (!CanBuy(game, player, resource, amount, out _)) return false;
        player.AddResource(ResourceType.Gold, -CostToBuy(game, resource, amount));
        player.AddResource(resource, amount);
        game.MarketPool[resource] = game.MarketStock(resource) - amount;
        return true;
    }

    /// <summary>
    /// Sells whatever a player holds above each ceiling they have set. Run for every player
    /// at the start of their turn, after income and before upkeep, so a surplus can pay the
    /// troops. Returns what was sold and the gold it was worth, for the player's message.
    /// </summary>
    public static (List<(ResourceType Resource, int Amount)> Sold, double Gold) AutoSell(Game game, Player player)
    {
        var sold = new List<(ResourceType, int)>();
        double gold = 0;
        if (!player.HasMarket) return (sold, gold);

        foreach (ResourceType resource in Traded)
        {
            if (!player.MarketCeiling.TryGetValue(resource, out int ceiling)) continue;
            int excess = player.GetResource(resource) - Math.Max(0, ceiling);
            if (excess <= 0) continue;
            gold += Sell(game, player, resource, excess);
            sold.Add((resource, excess));
        }
        return (sold, gold);
    }

    // ───────────────────────── the computer players ─────────────────────────

    /// <summary>What a computer player keeps of each resource; the rest it sells automatically.</summary>
    public static int AiCeiling(ResourceType resource) => resource == ResourceType.Uranium ? 6 : 60;

    /// <summary>Sets a computer player's ceilings, once it has a market.</summary>
    public static void AiSetCeilings(Player player)
    {
        foreach (ResourceType resource in Traded) player.MarketCeiling[resource] = AiCeiling(resource);
    }

    /// <summary>
    /// A computer player short of steel or oil, with gold to spare, buys a little: enough
    /// to keep building machines when it has no mine of its own. It never spends below a
    /// reserve of gold, and never buys uranium.
    /// </summary>
    public static void AiBuyShortfalls(Game game, Player player)
    {
        if (!player.HasMarket) return;
        const int wanted = 12, lot = 6, goldReserve = 25;
        foreach (ResourceType resource in new[] { ResourceType.Steel, ResourceType.Oil })
        {
            if (player.GetResource(resource) >= wanted) continue;
            int amount = Math.Min(lot, game.MarketStock(resource));
            if (amount <= 0) continue;
            if (player.Gold - CostToBuy(game, resource, amount) < goldReserve) continue;
            Buy(game, player, resource, amount);
        }
    }

    // ───────────────────────── what the player is told ─────────────────────────

    public static string Name(ResourceType resource) => ResourceRegistry.Get(resource).DisplayName.ToLowerInvariant();

    /// <summary>"12 steel and 5 oil for 7.5 gold"</summary>
    public static string Describe(List<(ResourceType Resource, int Amount)> sold, double gold)
    {
        var parts = sold.Select(s => $"{s.Amount} {Name(s.Resource)}").ToList();
        string goods = parts.Count <= 1 ? string.Join("", parts) : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
        return $"{goods} for {gold:0.#} gold";
    }
}
