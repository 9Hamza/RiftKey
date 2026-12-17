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
        /// <summary>RoleRate is the share of this champion's games played in this role.</summary>
        public double WinRate, RoleRate;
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

    /// <summary>One champion in one lane: how it did against every opponent, and a tip about the opponent asked for.</summary>
    internal sealed class Matchup
    {
        public Dictionary<int, Record> Against = new Dictionary<int, Record>();
        /// <summary>Who comes out ahead before the mid game, and who wins one on one. A champion's name, or EVEN.</summary>
        public string LaneWinner = "", DuelWinner = "";
        public string Tip = "";
        /// <summary>What most players bring into this exact matchup.</summary>
        public string Runes = "", Spells = "", Start = "", Boots = "", Skills = "";
    }

    internal interface IStats
    {
        Task<Champions> GetChampionsAsync();
        /// <summary>Every role and the champions played in it.</summary>
        Task<Dictionary<string, List<Standing>>> GetStandingsAsync(Champions champions);
        Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role);
        /// <summary>Null when OP.GG does not know this player.</summary>
        Task<Profile> GetProfileAsync(Person person);
    }
}
