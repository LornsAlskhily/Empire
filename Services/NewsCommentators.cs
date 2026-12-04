using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The Enterprise News Network's regular commentators. Each has a beat and a voice, and
/// is brought on after a headline to say something about it in character (NewsDesk).
///
///   Biff Upton, environment. Easy-going and entirely sincere. Whatever has happened, his
///   mind is on the wildlife, the river and the trees, and he is rarely thanked for it.
///
///   Carly Feeble, humanity. Kind, anxious and apologetic. She feels for everyone
///   involved, knows it changes nothing, and says so before anyone else can.
///
///   Albert Sagen and Mindy Curie, science. A double act: he reaches for the cosmos and
///   the long view, she brings him back to the facts in as few words as she can.
///
///   Gen. George Pattoff (Ret.), weapons and fighting. Loud, certain, and of the view
///   that every problem was caused by too few tanks. Not fond of aircraft, or of losing.
///
/// To add a line, add it to the topic it answers. To add a commentator, add an entry:
/// only the topics they would plausibly speak on, so that a comment always fits its story.
/// </summary>
public static class NewsCommentators
{
    /// <summary>What a comment is about. A battle is two topics: it reads differently won and lost.</summary>
    public enum Topic
    {
        BattleLost, BattleWon, CityFallen, CityDestroyed, PowerEliminated, HydrogenBomb,
        SiegeDeclared, SiegeLifted, Deficit, Recovered, AircraftLost, QuietTurn
    }

    public sealed class Commentator
    {
        public string Name;       // as credited on air
        public string Title;      // their beat
        public Dictionary<Topic, string[]> Lines = new Dictionary<Topic, string[]>();

        /// <summary>How they are introduced: "ENN military analyst Gen. George Pattoff (Ret.)".</summary>
        public string Credit => $"ENN {Title} {Name}";
    }

    public static readonly Commentator Biff = new Commentator
    {
        Name = "Biff Upton",
        Title = "environmental expert",
        Lines =
        {
            [Topic.BattleLost] = new[]
            {
                "\"Nobody's asking how the local badgers feel about all this. I'm asking.\"",
                "\"That was prime wetland, man. Was.\"",
                "\"You know what doesn't lose battles? A meadow. Just putting that out there.\""
            },
            [Topic.BattleWon] = new[]
            {
                "\"Great, sure, but somebody has to pick all that up. It's going to be the otters.\"",
                "\"A win, sure. A rough afternoon for about four hundred nesting birds.\""
            },
            [Topic.CityFallen] = new[]
            {
                "\"New management, same river. Could somebody, anybody, think about the river.\"",
                "\"Flags change. The drains still run into the same estuary, dude.\""
            },
            [Topic.CityDestroyed] = new[]
            {
                "\"Rubble is not a habitat. I've checked. I had a clipboard and everything.\"",
                "\"Nature will take it back. Give it sixty years and a lot of moss.\""
            },
            [Topic.PowerEliminated] = new[]
            {
                "\"Nature's going to reclaim all of it. Nature's patient like that.\""
            },
            [Topic.HydrogenBomb] = new[]
            {
                "\"So that's the ecosystem, then. All of it. I had a slideshow prepared.\"",
                "\"On the upside, no more litter. On the downside, everything else.\"",
                "\"I'm not angry. I'm just going to go and sit with a tree for a while. If I can find one.\""
            },
            [Topic.SiegeDeclared] = new[]
            {
                "\"With the roads cut, the deer are already coming back. Silver linings, people.\""
            },
            [Topic.Deficit] = new[]
            {
                "\"Idle factories. Honestly? Best thing to happen to the air round here in years.\""
            },
            [Topic.AircraftLost] = new[]
            {
                "\"That's a whole lot of aviation fuel in somebody's watershed.\"",
                "\"The plane's a write-off, sure. I'm more worried about the pond it found.\""
            },
            [Topic.QuietTurn] = new[]
            {
                "with the pollen count: high. Tank count: also high.",
                "reminds viewers that a forest takes eighty years to grow and one afternoon to drive a tank through.",
                "reports the geese are heading south early this year. He says the geese know something."
            }
        }
    };

    public static readonly Commentator Carly = new Commentator
    {
        Name = "Carly Feeble",
        Title = "humanity expert",
        Lines =
        {
            [Topic.BattleLost] = new[]
            {
                "\"I just think... those were somebody's sons. Mostly. I didn't count, I'm sorry.\"",
                "\"Has anyone tried talking? I tried. Nobody picked up.\"",
                "\"I feel dreadful about it, which I'm told does not help.\""
            },
            [Topic.BattleWon] = new[]
            {
                "\"I suppose congratulations are in order. I'm not going to offer them. But I suppose.\"",
                "\"Somebody won, and I'm glad for them, and I feel just terrible about being glad.\""
            },
            [Topic.CityFallen] = new[]
            {
                "\"Change is hard on ordinary people. So, it turns out, is artillery.\"",
                "\"I do hope the new people are nice. I've no reason to think so. I just hope.\""
            },
            [Topic.CityDestroyed] = new[]
            {
                "\"I had a pen friend there. I say had.\"",
                "\"There was a little bakery. I'm sorry, I'll be all right in a moment.\""
            },
            [Topic.PowerEliminated] = new[]
            {
                "\"A whole people, gone. I've written a strongly worded poem.\""
            },
            [Topic.HydrogenBomb] = new[]
            {
                "\"I... no. I'm sorry. I need a minute. Possibly a decade.\"",
                "\"I had some remarks prepared about dialogue. I've put them away.\""
            },
            [Topic.SiegeDeclared] = new[]
            {
                "\"There are people in there. I'd like that noted. Noted by whom, I'm not sure.\"",
                "\"I've started a petition. I can't get it in to them, obviously, but I've started it.\""
            },
            [Topic.SiegeLifted] = new[]
            {
                "\"They're out. Oh, thank goodness. I'd been holding my breath, which achieved nothing.\""
            },
            [Topic.Deficit] = new[]
            {
                "\"The soldiers haven't been paid. They have families. I checked, and then wished I hadn't.\""
            },
            [Topic.Recovered] = new[]
            {
                "\"They're being paid again, which is lovely. I do worry what they'll be asked to do for it.\""
            },
            [Topic.AircraftLost] = new[]
            {
                "\"I do hope the pilot had a nice life, up to that point.\""
            },
            [Topic.QuietTurn] = new[]
            {
                "with today's thought: could everyone just be a bit kinder? No? All right.",
                "asks viewers to write to a soldier. She is aware they may write back.",
                "would like it known that she is available to mediate. She has been available for some time."
            }
        }
    };

    public static readonly Commentator Science = new Commentator
    {
        Name = "Albert Sagen and Mindy Curie",
        Title = "science experts",
        Lines =
        {
            [Topic.BattleLost] = new[]
            {
                "Sagen: \"On the cosmic scale, this defeat is a mote of dust.\" Curie: \"On the local scale it is a tank on fire.\"",
                "Curie: \"Every action has an equal and opposite reaction.\" Sagen: \"This one seems to have been rather more than equal.\""
            },
            [Topic.BattleWon] = new[]
            {
                "Sagen: \"A triumph of the human spirit.\" Curie: \"A triumph of mass and velocity. The spirit was not measured.\"",
                "Curie: \"The result was predictable.\" Sagen: \"She says that afterwards. Every time.\""
            },
            [Topic.CityFallen] = new[]
            {
                "Curie: \"Statistically, cities change hands.\" Sagen: \"Across the vastness of time, all of them do.\""
            },
            [Topic.CityDestroyed] = new[]
            {
                "Sagen: \"Matter is never destroyed, only rearranged.\" Curie: \"It has been rearranged a great deal.\""
            },
            [Topic.PowerEliminated] = new[]
            {
                "Sagen: \"Extinction is the rule. Survival is the exception.\" Curie: \"He says that at parties.\""
            },
            [Topic.HydrogenBomb] = new[]
            {
                "Sagen: \"For one instant, a star was born on the surface of our world.\" Curie: \"It was fusion, Albert. It is always fusion.\"",
                "Sagen: \"We are all made of star stuff.\" Curie: \"Some of us more recently than others.\"",
                "Curie: \"I would remind viewers that we advised against this.\" Sagen: \"In a paper. With graphs. Nobody reads the graphs.\""
            },
            [Topic.SiegeDeclared] = new[]
            {
                "Sagen: \"What we have here is a closed system.\" Curie: \"With predictable results.\""
            },
            [Topic.Deficit] = new[]
            {
                "Curie: \"Gold is conserved. It is neither created nor destroyed, merely spent.\" Sagen: \"Billions and billions of it.\""
            },
            [Topic.AircraftLost] = new[]
            {
                "Curie: \"Fuel is finite. This is not new science.\" Sagen: \"And yet it goes on surprising people.\""
            },
            [Topic.QuietTurn] = new[]
            {
                "Sagen: \"Consider this small bright dot we call home.\" Curie: \"He means the map. It's quiet.\"",
                "Curie: \"Nothing happened today.\" Sagen: \"Nothing, Mindy, is one of the great mysteries.\" Curie: \"It is also what happened.\"",
                "Sagen: \"Uranium has a half-life of four and a half billion years.\" Curie: \"Do not keep it in the shed.\""
            }
        }
    };

    public static readonly Commentator Pattoff = new Commentator
    {
        Name = "Gen. George Pattoff (Ret.)",
        Title = "military analyst",
        Lines =
        {
            [Topic.BattleLost] = new[]
            {
                "\"You don't lose a battle like that by accident. You lose it by not bringing enough tanks.\"",
                "\"In my day we called that a tactical embarrassment. We still do.\"",
                "\"Somebody forgot the first rule of fighting, which is don't lose.\"",
                "\"I've seen better planning at a picnic. And I've been to some terrible picnics.\""
            },
            [Topic.BattleWon] = new[]
            {
                "\"Now that is how it's done. Hit them hard, then hit them again while they're writing the report.\"",
                "\"Textbook. I wrote the textbook. It was not well reviewed.\"",
                "\"A fine action. I'd have used more artillery, but then I always say that.\""
            },
            [Topic.CityFallen] = new[]
            {
                "\"A city doesn't fall. It's pushed.\"",
                "\"Taking a city is the easy part. Holding it is where the paperwork starts.\""
            },
            [Topic.CityDestroyed] = new[]
            {
                "\"You can't garrison a hole in the ground. I've tried.\""
            },
            [Topic.PowerEliminated] = new[]
            {
                "\"They fought, they lost. That's the whole history of warfare, minus the footnotes.\""
            },
            [Topic.HydrogenBomb] = new[]
            {
                "\"I commanded men for forty years, and I have nothing clever to say about that.\"",
                "\"That's not soldiering. I don't know what that is. Somebody get me my hat.\""
            },
            [Topic.SiegeDeclared] = new[]
            {
                "\"Surrounded? Good. Now they can attack in any direction.\"",
                "\"A siege is just a battle with better catering for one side.\""
            },
            [Topic.SiegeLifted] = new[]
            {
                "\"Never doubted it. I said so at the time. Quietly. To my wife.\""
            },
            [Topic.Deficit] = new[]
            {
                "\"An army marches on its stomach, and its stomach wants paying.\"",
                "\"You can run out of fuel, or shells, or luck. Running out of money is just careless.\""
            },
            [Topic.Recovered] = new[]
            {
                "\"Paid troops fight. Unpaid troops write letters. I know which I'd rather read.\""
            },
            [Topic.AircraftLost] = new[]
            {
                "\"A pilot who runs out of fuel has run out of excuses.\"",
                "\"Aeroplanes. I never trusted anything that can't dig in.\""
            },
            [Topic.QuietTurn] = new[]
            {
                "says it's quiet. He doesn't like it. He didn't like it in '44 either, and he wasn't there.",
                "has been asked what he would do. He would bring more tanks. He was not asked how many.",
                "reminds viewers that a quiet front is a front where somebody is counting."
            }
        }
    };

    public static readonly IReadOnlyList<Commentator> All = new[] { Biff, Carly, Science, Pattoff };

    /// <summary>How many quiet-turn lines they have between them (NewsDesk.Fluff weighs its pick by it).</summary>
    public static int QuietLineCount => All.Sum(c => c.Lines.TryGetValue(Topic.QuietTurn, out string[] lines) ? lines.Length : 0);

    // The last few lines used, so the same remark is not heard twice running
    private static readonly Queue<string> recent = new Queue<string>();
    private const int Remembered = 12;

    /// <summary>
    /// One commentator's remark on a topic, credited: who would speak on it is chosen at
    /// random among those with something to say, avoiding lines used lately. Null when
    /// nobody has a line for the topic.
    /// </summary>
    public static string Comment(Topic topic, Random random)
    {
        var options = All.Where(c => c.Lines.ContainsKey(topic))
                         .SelectMany(c => c.Lines[topic].Select(line => (Who: c, Line: line))).ToList();
        if (options.Count == 0) return null;

        // Prefer a line not heard lately. When every line on the topic has been (a topic
        // with few lines), anything but the one heard last.
        var fresh = options.Where(o => !recent.Contains(o.Line)).ToList();
        if (fresh.Count == 0)
        {
            string last = recent.LastOrDefault();
            fresh = options.Where(o => o.Line != last).ToList();
            if (fresh.Count == 0) fresh = options;
        }
        var chosen = fresh[random.Next(fresh.Count)];

        recent.Enqueue(chosen.Line);
        while (recent.Count > Remembered) recent.Dequeue();

        // A quiet-turn line is written to follow the name ("... with the pollen count");
        // a double act already names its speakers; anything else is a quotation.
        if (topic == Topic.QuietTurn && !chosen.Line.StartsWith("Sagen:") && !chosen.Line.StartsWith("Curie:"))
            return $"{chosen.Who.Credit} {chosen.Line}";
        return $"{chosen.Who.Credit}: {chosen.Line}";
    }
}
