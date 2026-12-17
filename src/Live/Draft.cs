using System;
using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    /// <summary>Champion select as this player can see it. It holds champions only, never who is playing them.</summary>
    internal sealed class Draft
    {
        public sealed class Seat
        {
            public int Champion;
            /// <summary>Null when League does not say, which is normal for the enemy team.</summary>
            public string Role;
        }

        public string Role;
        /// <summary>What this player locked in. Zero until then.</summary>
        public int Locked;
        public List<Seat> Allies = new List<Seat>(), Enemies = new List<Seat>();
        /// <summary>Banned, picked, or already shown by a teammate.</summary>
        public HashSet<int> Taken = new HashSet<int>();
        /// <summary>Modes like ARAM hand out champions, so there is nothing to suggest.</summary>
        public bool IsRandom;

        public static Draft Read(Dictionary<string, object> session)
        {
            var mine = session.ContainsKey("localPlayerCellId") ? session.Whole("localPlayerCellId") : -1;
            var done = session.List("actions").OfType<object[]>().SelectMany(round => round.OfType<Dictionary<string, object>>())
                .Where(a => a.Flag("completed") && a.Whole("championId") > 0).ToList();
            var myTeam = session.Items("myTeam").ToList();
            var allies = myTeam.Where(p => p.Whole("cellId") != mine).ToList();
            var enemies = session.Items("theirTeam").ToList();
            var bans = session.Map("bans");
            var me = myTeam.FirstOrDefault(p => p.Whole("cellId") == mine);
            var hasLocked = done.Any(a => a.Text("type") == "pick" && a.Whole("actorCellId") == mine);

            var draft = new Draft
            {
                Role = Roles.FromLeague(me.Text("assignedPosition")),
                Locked = hasLocked ? me.Whole("championId") : 0, // the seat also knows about a swap afterwards
                Allies = Seats(allies), Enemies = Seats(enemies), IsRandom = session.Flag("benchEnabled")
            };
            draft.Taken.UnionWith(done.Where(a => a.Text("type") == "ban").Select(a => a.Whole("championId")));
            draft.Taken.UnionWith(bans.List("myTeamBans").Concat(bans.List("theirTeamBans")).Select(b => (int)Json.ToNumber(b)));
            draft.Taken.UnionWith(allies.Concat(enemies).Select(p => p.Whole("championId")));
            draft.Taken.UnionWith(allies.Select(p => p.Whole("championPickIntent")));
            return draft;
        }

        private static List<Seat> Seats(IEnumerable<Dictionary<string, object>> players) => players
            .Where(p => p.Whole("championId") > 0)
            .Select(p => new Seat { Champion = p.Whole("championId"), Role = Roles.FromLeague(p.Text("assignedPosition")) }).ToList();

        /// <summary>
        /// Works out who plays where from how often each champion plays each role, looking for the line up that fits best as a whole.
        /// </summary>
        public static Dictionary<int, string> GuessRoles(IReadOnlyList<Seat> seats, Dictionary<string, List<Standing>> standings)
        {
            const double almostNever = .005;
            double Fit(Seat seat, string role) => seat.Role != null ? (seat.Role == role ? 1 : 0.0001)
                : Math.Max(almostNever, standings[role].FirstOrDefault(s => s.Champion == seat.Champion)?.RoleRate ?? 0);

            Dictionary<int, string> best = new Dictionary<int, string>();
            var bestFit = double.NegativeInfinity;
            var chosen = new string[Math.Min(seats.Count, Roles.All.Length)];
            void Place(int at, double fit)
            {
                if (at == chosen.Length)
                {
                    if (fit <= bestFit) return;
                    bestFit = fit;
                    best = chosen.Select((role, i) => new { role, seats[i].Champion }).GroupBy(x => x.Champion).ToDictionary(g => g.Key, g => g.First().role);
                    return;
                }
                foreach (var role in Roles.All.Where(r => Array.IndexOf(chosen, r, 0, at) < 0))
                {
                    chosen[at] = role;
                    Place(at + 1, fit + Math.Log(Fit(seats[at], role)));
                }
            }
            Place(0, 0);
            return best;
        }
    }
}
