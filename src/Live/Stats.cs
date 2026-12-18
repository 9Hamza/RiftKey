using System.Collections.Generic;
using System.Threading.Tasks;

namespace RiftKey
{
    internal static class Roles
    {
        public static readonly string[] All = { "top", "jungle", "mid", "adc", "support" };

        /// <summary>Turns League's MIDDLE, bottom or UTILITY into mid, adc and support. Null when there is no role.</summary>
        public static string FromLeague(string position)
        {
            switch ((position ?? "").ToLowerInvariant())
            {
                case "top": return "top";
                case "jungle": return "jungle";
                case "middle": case "mid": return "mid";
                case "bottom": case "adc": return "adc";
                case "utility": case "support": return "support";
                default: return null;
            }
        }
    }

    /// <summary>How a champion does in one role.</summary>
    internal sealed class Standing
    {
        public int Champion, Games, Tier;
        /// <summary>RoleRate is the share of this champion's games played in this role. PickRate is how often it shows up there.</summary>
        public double WinRate, RoleRate, PickRate;
        /// <summary>Its own record in the lanes it does worst in. Empty when the site does not say.</summary>
        public Dictionary<int, Record> Worst = new Dictionary<int, Record>();
    }

    /// <summary>Every role and the champions played in it, for one group of ranks.</summary>
    internal sealed class StandingsBook
    {
        public Dictionary<string, List<Standing>> Roles = new Dictionary<string, List<Standing>>();
        public string Rank = StatRanks.Default, Source = "";
        public bool IsStale;
    }

    internal sealed class Record
    {
        public int Games, Wins;
        public double Kills, Deaths, Assists;
        public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
    }

    internal sealed class Profile
    {
        public string Tier = "";
        public int Division, Points;
        public Record Solo = new Record();
        public bool IsOnStreak;
        /// <summary>Only their most played champions this season, not every one.</summary>
        public Dictionary<int, Record> Champions = new Dictionary<int, Record>();
    }

    /// <summary>One champion in one lane against every opponent, put together from several sites.</summary>
    internal sealed class LaneTable
    {
        /// <summary>This champion's own record against each opponent.</summary>
        public Dictionary<int, Record> Against = new Dictionary<int, Record>();
        /// <summary>The sites that answered, and those of them that could only give what was saved earlier.</summary>
        public List<string> Sources = new List<string>(), Stale = new List<string>();
    }

    /// <summary>A rune, spell, item or ability with its picture.</summary>
    internal sealed class Named
    {
        public int Id;
        public string Name = "", Icon = "";
        /// <summary>How many of it, for the items a game starts with.</summary>
        public int Count = 1;
        /// <summary>Q, W, E or R for an ability.</summary>
        public string Key = "";
    }

    /// <summary>What most players bring, by number, as the sites send it.</summary>
    internal sealed class RawSetup
    {
        public int PrimaryTree, SecondaryTree, Boots;
        public int[] Perks = new int[0], Shards = new int[0], Spells = new int[0], Start = new int[0], Core = new int[0];
        public string[] Skills = new string[0];
        public bool IsComplete => PrimaryTree > 0 && Perks.Length >= 6 && Spells.Length == 2 && Core.Length > 0 && Skills.Length == 3;
    }

    /// <summary>The same, ready to draw the way League shows it.</summary>
    internal sealed class Setup
    {
        public Named PrimaryTree, SecondaryTree, Keystone, Boots;
        public List<Named> Primary = new List<Named>(), Secondary = new List<Named>(), Shards = new List<Named>();
        public List<Named> Spells = new List<Named>(), Start = new List<Named>(), Core = new List<Named>(), Skills = new List<Named>();
        /// <summary>Where it comes from, in words for the page.</summary>
        public string Source = "";
    }

    /// <summary>One champion against one opponent: who is ahead, a tip, and what to bring.</summary>
    internal sealed class Matchup
    {
        /// <summary>Who comes out ahead before the mid game, and who wins one on one. A champion's name, or EVEN.</summary>
        public string LaneWinner = "", DuelWinner = "";
        /// <summary>Empty unless it is about this exact matchup.</summary>
        public string Tip = "";
        public Setup Setup;
        public RawSetup Raw;
        /// <summary>OP.GG's own table, the champion against everyone.</summary>
        public Dictionary<int, Record> Against = new Dictionary<int, Record>();
    }

    internal interface IStats
    {
        Task<Champions> GetChampionsAsync();
        /// <summary>For the rank closest to <paramref name="tier"/> that has enough games.</summary>
        Task<StandingsBook> GetStandingsAsync(Champions champions, string tier);
        /// <summary><paramref name="other"/> is anyone else in the role. One of the sites needs a second champion to answer.</summary>
        Task<LaneTable> GetLaneAsync(Champion champion, Champion other, string role, string rank);
        /// <summary>The opponent may be null, which leaves only what to bring.</summary>
        Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role, string rank, string version);
        /// <summary>Null when OP.GG does not know this player.</summary>
        Task<Profile> GetProfileAsync(Person person);
        /// <summary>The champions this player really plays in ranked. Null when no site knows them.</summary>
        Task<Dictionary<int, Record>> GetPoolAsync(Person person);
    }
}
