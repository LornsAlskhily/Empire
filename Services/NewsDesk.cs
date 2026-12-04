using System;
using System.Collections.Generic;
using System.Linq;

public enum NewsKind
{
    Battle, StructureCaptured, StructureDestroyed, PlayerEliminated, HydrogenBomb,
    SiegeDeclared, SiegeLifted, Deficit, Recovered, AircraftLost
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
}

/// <summary>
/// The Enterprise News Network: turns a turn's NewsEvents into the headlines the human
/// player sees. No window code, so the wording and the rules can be tested.
///
/// The ticker shows only when there is news. Canned colour is used sparingly: as a
/// sign-off on some real headlines, and as a quiet-turn item no more often than every
/// QuietGap turns. A ticker that always has something to say is one the player learns
/// not to read.
/// </summary>
public static class NewsDesk
{
    /// <summary>Turns between quiet-turn items, at the least.</summary>
    public const int QuietGap = 8;

    private static readonly string[] Openers =
    {
        "ENN reports", "This just in from ENN:", "ENN can confirm", "Breaking on ENN:", "ENN correspondents report"
    };

    private static readonly string[] DefeatSignOffs =
    {
        "Analysts call it \"a learning experience.\"",
        "A spokesman described the withdrawal as \"entirely planned.\"",
        "Markets were unmoved.",
        "The Commander's office declined to comment.",
        "Experts recommend bringing more next time."
    };

    private static readonly string[] VictorySignOffs =
    {
        "Crowds gathered in the capital.",
        "Recruiting offices report long queues.",
        "The opposition called the result \"regrettable.\"",
        "Medals are being struck as we speak."
    };

    private static readonly string[] QuietItems =
    {
        "ENN weather: clear skies over the front, with a chance of artillery by evening.",
        "ENN business: steel futures are up on rumours of somebody, somewhere, building tanks.",
        "ENN reports all quiet. Our correspondents are suspicious.",
        "ENN sport: the inter-service football final was postponed after the pitch was requisitioned.",
        "ENN opinion: is it time the generals looked at a map? Our panel is divided.",
        "ENN travel: border crossings remain closed until further notice. They have been closed for some time.",
        "ENN science: boffins say uranium is \"probably fine\" to keep in the shed.",
        "ENN reminds viewers that sappers are people too."
    };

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
            NewsKind.StructureCaptured or NewsKind.StructureDestroyed or NewsKind.PlayerEliminated or NewsKind.HydrogenBomb => true,
            _ => item.SubjectId == humanId
        };

    /// <summary>
    /// The headlines for everything in the queue, which it empties. Battles between the
    /// same two sides with the same winner are told as one story. With no news, and none
    /// of the quiet kind for QuietGap turns, one canned item.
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

        foreach (var story in events.Where(e => e.Kind == NewsKind.Battle).GroupBy(e => (e.ActorId, e.SubjectId)))
            headlines.Add(Battle(game, humanId, story.ToList(), random));

        foreach (NewsEvent item in events.Where(e => e.Kind != NewsKind.Battle))
        {
            string line = Other(game, humanId, item, random);
            if (line != null) headlines.Add(line);
        }

        if (headlines.Count == 0 && game.TurnNumber > 5 && game.TurnNumber - game.LastQuietNewsTurn >= QuietGap)
        {
            game.LastQuietNewsTurn = game.TurnNumber;
            headlines.Add(Pick(QuietItems, random));
        }
        return headlines;
    }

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
        else if (random.Next(3) == 0) body += " " + Pick(humanLost ? DefeatSignOffs : VictorySignOffs, random);
        return body;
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
            case NewsKind.AircraftLost:
                return $"{opener} {Possessive(subject)} {item.SubjectUnit?.ToLowerInvariant() ?? "aircraft"} has gone down out of fuel. No survivors are expected.";
            default:
                return null;
        }
    }
}
