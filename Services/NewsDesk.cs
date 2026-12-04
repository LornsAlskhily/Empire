using System;
using System.Collections.Generic;
using System.Linq;

public enum NewsKind
{
    Battle, StructureCaptured, StructureDestroyed, PlayerEliminated, HydrogenBomb,
    SiegeDeclared, SiegeLifted, Deficit, Recovered, AircraftLost, MarketWatch
}

/// <summary>
/// Something that happened and might make the Enterprise News Network ticker. The engine
/// only records the facts (Game.News); NewsDesk decides what the player may know and how
/// it is said.
/// </summary>
public class NewsEvent
{
    public NewsKind Kind;
    public int Turn;

    // Battle: winner and loser (-1 when both units were lost). Capture: new and old owner.
    // Hydrogen bomb: who dropped it and on whom. Others: the player it concerns, as Subject.
    public int ActorId = -1, SubjectId = -1;
    public string ActorUnit, SubjectUnit;   // unit type names: the winner's and the loser's
    public string Promotion;                // "Veteran" or "Elite" when the winner was promoted
    public string Place;                    // a structure's name
    public bool Retracted;                  // a fight the player broke off: it did not happen

    // Market Watch: each traded resource's price now, and when Market Watch last ran
    public List<(ResourceType Resource, double Now, double Before)> Prices;
}

/// <summary>
/// The Enterprise News Network: turns a turn's NewsEvents into the headlines the human
/// player sees. No window code, so the wording and the rules can be tested.
///
/// The ticker shows only when there is news. Colour is used sparingly: one of the
/// commentators (NewsCommentators) is brought on after some headlines, never more than
/// MostComments in one turn's news. When QuietGap turns have gone by with nothing to
/// report, one item of fluff runs (QuietItems, or a commentator's quiet-turn line), and
/// then the count starts again.
/// </summary>
public static class NewsDesk
{
    /// <summary>Turns with nothing on the ticker before an item of fluff is run.</summary>
    public const int QuietGap = 3;

    private static readonly string[] Openers =
    {
        "ENN reports", "This just in from ENN:", "ENN can confirm", "Breaking on ENN:", "ENN correspondents report"
    };

    /// <summary>Commentators heard in one turn's news, at the most. A hydrogen bomb always gets one.</summary>
    public const int MostComments = 2;

    /// <summary>The network's own fluff, for a quiet stretch. The commentators have more of their own.</summary>
    public static readonly string[] QuietItems =
    {
        "ENN weather: clear skies over the front, with a chance of artillery by evening.",
        "ENN business: steel futures are up on rumours of somebody, somewhere, building tanks.",
        "ENN reports all quiet. Our correspondents are suspicious.",
        "ENN sport: the inter-service football final was postponed after the pitch was requisitioned.",
        "ENN opinion: is it time the generals looked at a map? Our panel is divided.",
        "ENN travel: border crossings remain closed until further notice. They have been closed for some time.",
        "ENN science: boffins say uranium is \"probably fine\" to keep in the shed.",
        "ENN reminds viewers that sappers are people too.",
        "ENN weather: fog over the lowlands, lifting by noon to reveal more fog.",
        "ENN business: gold holds steady. Nobody will say where it is being held.",
        "ENN sport: the army beat the navy at chess. The navy disputes the map.",
        "ENN traffic: delays on all roads east. A column of tanks has the right of way and knows it.",
        "ENN culture: the national orchestra has lost its brass section to the munitions drive.",
        "ENN reports the price of boots has doubled. Left boots remain cheaper.",
        "ENN farming: a record harvest is expected, provided nobody parks on it.",
        "ENN notes the anniversary of the last peace conference. Refreshments were served.",
        "ENN health: doctors advise against standing near artillery. The study took three years.",
        "ENN lost and found: one bridge, last seen spanning a river. Sappers are helping with enquiries.",
        "ENN education: schools reopen this week. Geography lessons have been revised again.",
        "ENN consumer watch: tinned rations rated \"edible\" by a panel of people who had no choice.",
        "ENN horoscopes: Aries, avoid open ground. Everyone else, likewise.",
        "ENN technology: a new satellite can read a newspaper from orbit. It prefers the sports pages.",
        "ENN reports a spy has been found in the capital. He was asking for directions.",
        "ENN gardening: now is the time to plant. Check for mines first.",
        "ENN shipping forecast: seas moderate, submarines occasional, visibility none of your business.",
        "ENN poll: nine in ten citizens support the war effort. The tenth has been located.",
        "ENN motoring: the new tank does four miles to the gallon. Critics call it thirsty; crews call it home.",
        "ENN history corner: on this day, nothing happened. Historians are grateful.",
        "ENN aviation: all flights are on time. All flights are military.",
        "ENN reports the miners have struck. Oil, that is. Production continues.",
        "ENN property: charming base, sea views, needs some work. Shipyard included.",
        "ENN correction: yesterday's map was printed upside down. The front has not moved.",
        "ENN obituaries are running late. We apologise for the backlog.",
        "ENN finance: the treasury says reserves are \"adequate\". It said the same last time.",
        "ENN food: this week's recipe is soup. Next week's recipe is also soup.",
        "ENN reports a general has retired to write his memoirs. Three chapters are classified."
    };

    // The fluff run lately, so an item does not come round again for a long while
    private static readonly Queue<string> recentFluff = new Queue<string>();
    private const int FluffRemembered = 24;

    /// <summary>
    /// One item for a quiet stretch: the network's own or a commentator's, each line with
    /// the same chance, and none that has run in the last FluffRemembered.
    /// </summary>
    public static string Fluff(Random random)
    {
        string item = null;
        for (int tries = 0; tries < 40; tries++)
        {
            int own = QuietItems.Length, guests = NewsCommentators.QuietLineCount;
            item = random.Next(own + guests) < own
                ? Pick(QuietItems, random)
                : NewsCommentators.Comment(NewsCommentators.Topic.QuietTurn, random) ?? Pick(QuietItems, random);
            if (!recentFluff.Contains(item)) break;
        }
        recentFluff.Enqueue(item);
        while (recentFluff.Count > FluffRemembered) recentFluff.Dequeue();
        return item;
    }

    /// <summary>The first thing on the ticker in a new game.</summary>
    public static string Welcome(string commanderName) =>
        $"Welcome Emperor {(string.IsNullOrWhiteSpace(commanderName) ? "Commander" : commanderName.Trim())}, your future is in your hands. This is ENN.";

    private static string Pick(string[] lines, Random random) => lines[random.Next(lines.Length)];

    private static string Name(Game game, int playerId)
    {
        Player player = game.Players.FirstOrDefault(p => p.PlayerId == playerId);
        if (player == null) return "an unknown power";
        return player.Name == "Commander" ? "the Commander" : player.Name;   // a title takes the article, a name does not
    }

    private static string Possessive(string name) => name.EndsWith("s", StringComparison.Ordinal) ? name + "'" : name + "'s";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    private static string Count(IEnumerable<string> units) =>
        string.Join(", ", units.Where(u => u != null).GroupBy(u => u).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}{(g.Count() == 1 ? "" : "s")}"));

    /// <summary>
    /// Whether the human may hear of it. A fight is news only to those who were in it:
    /// reporting two other powers' battles would give away what the fog of war hides.
    /// A city changing hands, a power eliminated and a hydrogen bomb are known to all.
    /// A siege, a deficit and a lost aircraft are the human's own business only.
    /// </summary>
    public static bool Reportable(NewsEvent item, int humanId) =>
        !item.Retracted && item.Kind switch
        {
            NewsKind.Battle => item.ActorId == humanId || item.SubjectId == humanId,
            NewsKind.StructureCaptured or NewsKind.StructureDestroyed or NewsKind.PlayerEliminated or NewsKind.HydrogenBomb
                or NewsKind.MarketWatch => true,
            _ => item.SubjectId == humanId
        };

    /// <summary>
    /// The headlines for everything in the queue, which it empties. Battles between the
    /// same two sides with the same winner are told as one story. With nothing on the
    /// ticker for QuietGap turns, one item of fluff.
    /// </summary>
    public static List<string> Compose(Game game, int humanId, Random random = null)
    {
        random ??= Random.Shared;
        var events = new List<NewsEvent>();
        while (game.News.Count > 0)
        {
            NewsEvent item = game.News.Dequeue();
            if (Reportable(item, humanId)) events.Add(item);
        }

        var headlines = new List<string>();
        int comments = 0;

        // After a headline, sometimes, one of the commentators: always for a hydrogen
        // bomb, otherwise about one headline in two, and no more than MostComments a turn
        void Add(string headline, NewsCommentators.Topic? topic)
        {
            if (headline == null) return;
            bool must = topic == NewsCommentators.Topic.HydrogenBomb;
            if (topic.HasValue && (must || (comments < MostComments && random.Next(2) == 0)))
            {
                string remark = NewsCommentators.Comment(topic.Value, random);
                if (remark != null)
                {
                    headline += " " + remark;
                    comments++;
                }
            }
            headlines.Add(headline);
        }

        foreach (var story in events.Where(e => e.Kind == NewsKind.Battle).GroupBy(e => (e.ActorId, e.SubjectId)))
        {
            NewsEvent first = story.First();
            NewsCommentators.Topic? topic = first.ActorId < 0 ? (NewsCommentators.Topic?)null
                : first.SubjectId == humanId ? NewsCommentators.Topic.BattleLost : NewsCommentators.Topic.BattleWon;
            Add(Battle(game, humanId, story.ToList(), random), topic);
        }

        foreach (NewsEvent item in events.Where(e => e.Kind != NewsKind.Battle))
            Add(Other(game, humanId, item, random), TopicOf(item.Kind));

        // Real news restarts the count. With none for QuietGap turns, one item of fluff,
        // which restarts it too: fluff every QuietGap turns of quiet, never beside real news.
        if (headlines.Count > 0)
            game.LastNewsTurn = game.TurnNumber;
        else if (game.TurnNumber - game.LastNewsTurn >= QuietGap)
        {
            game.LastNewsTurn = game.TurnNumber;
            headlines.Add(Fluff(random));
        }
        return headlines;
    }

    private static NewsCommentators.Topic? TopicOf(NewsKind kind) => kind switch
    {
        NewsKind.StructureCaptured => NewsCommentators.Topic.CityFallen,
        NewsKind.StructureDestroyed => NewsCommentators.Topic.CityDestroyed,
        NewsKind.PlayerEliminated => NewsCommentators.Topic.PowerEliminated,
        NewsKind.HydrogenBomb => NewsCommentators.Topic.HydrogenBomb,
        NewsKind.SiegeDeclared => NewsCommentators.Topic.SiegeDeclared,
        NewsKind.SiegeLifted => NewsCommentators.Topic.SiegeLifted,
        NewsKind.Deficit => NewsCommentators.Topic.Deficit,
        NewsKind.Recovered => NewsCommentators.Topic.Recovered,
        NewsKind.AircraftLost => NewsCommentators.Topic.AircraftLost,
        _ => null
    };

    private static string Battle(Game game, int humanId, List<NewsEvent> fights, Random random)
    {
        NewsEvent first = fights[0];
        string opener = Pick(Openers, random);
        string battles = fights.Count == 1 ? "a battle" : $"{fights.Count} battles";

        if (first.ActorId < 0)   // both units lost
            return $"{opener} a costly exchange: {Count(fights.SelectMany(f => new[] { f.ActorUnit, f.SubjectUnit }))} lost, with nothing to show for it.";

        string winner = Name(game, first.ActorId), loser = Name(game, first.SubjectId);
        bool humanLost = first.SubjectId == humanId;
        string lost = Count(fights.Select(f => f.SubjectUnit)) + " lost";

        string promoted = string.Join(" ", fights.Where(f => f.Promotion != null)
            .Select(f => $"{Capital(Possessive(winner))} {f.ActorUnit.ToLowerInvariant()} was promoted to {f.Promotion}."));

        string body = humanLost
            ? $"{opener} {loser} has lost {battles} to {winner}. {Capital(lost)}."
            : $"{opener} {winner} has won {battles} against {loser}. {Capital(lost)}.";
        if (promoted.Length > 0) body += " " + promoted;
        return body;
    }

    /// <summary>"ENN Market Watch: steel 0.62 gold, up 24%. Oil 0.75, steady. Uranium 3.10, down 22%."</summary>
    public static string MarketWatch(NewsEvent item)
    {
        var parts = new List<string>();
        foreach (var (resource, now, before) in item.Prices ?? new List<(ResourceType, double, double)>())
        {
            double change = before > 0 ? (now - before) / before : 0;
            string move = Math.Abs(change) < 0.05 ? "steady" : $"{(change > 0 ? "up" : "down")} {Math.Abs(change):P0}";
            string name = Capital(Market.Name(resource));
            parts.Add(parts.Count == 0 ? $"{name.ToLowerInvariant()} {now:0.00} gold a unit, {move}" : $"{name} {now:0.00}, {move}");
        }
        return "ENN Market Watch: " + string.Join(". ", parts) + ".";
    }

    private static string Other(Game game, int humanId, NewsEvent item, Random random)
    {
        string opener = Pick(Openers, random);
        string actor = Name(game, item.ActorId), subject = Name(game, item.SubjectId);
        switch (item.Kind)
        {
            case NewsKind.StructureCaptured:
                return $"{opener} {item.Place} has fallen. {Capital(actor)} now holds what was {Possessive(subject)}.";
            case NewsKind.StructureDestroyed:
                return $"{opener} {item.Place} is no more. {Capital(Possessive(subject))} loss is being counted.";
            case NewsKind.PlayerEliminated:
                return $"{opener} the end of {subject}. Nothing remains of their forces.";
            case NewsKind.HydrogenBomb:
                return $"ENN SPECIAL BULLETIN: a hydrogen bomb has been detonated over {item.Place ?? "the front"} by {actor}."
                       + (item.SubjectId >= 0 ? $" {Capital(Possessive(subject))} losses are total." : "");
            case NewsKind.SiegeDeclared:
                return $"{opener} {item.Place} is surrounded. Nothing is getting in or out.";
            case NewsKind.SiegeLifted:
                return $"{opener} the siege of {item.Place} has been lifted. Supplies are moving again.";
            case NewsKind.Deficit:
                return $"{opener} {Possessive(subject)} treasury is empty. Troops are going unpaid and the factories are idle.";
            case NewsKind.Recovered:
                return $"{opener} {subject} is paying the troops again. Production has resumed.";
            case NewsKind.MarketWatch:
                return MarketWatch(item);
            case NewsKind.AircraftLost:
                return $"{opener} {Possessive(subject)} {item.SubjectUnit?.ToLowerInvariant() ?? "aircraft"} has gone down out of fuel. No survivors are expected.";
            default:
                return null;
        }
    }
}
