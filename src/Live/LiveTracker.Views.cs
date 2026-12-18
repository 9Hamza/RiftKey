using System.Collections.Generic;
using System.Linq;

namespace RiftKey
{
    /// <summary>Turns what is known into what the page draws. Anything still being looked up is marked, never made up.</summary>
    internal sealed partial class LiveTracker
    {
        private const int SuggestionCount = 5;
        private const string Waiting = "waiting", Failed = "failed", Ready = "ready";
        private const string Counter = "counter", Blind = "blind";
        private const string NoAnswer = "Could not reach the stats sites. Trying again in a moment.";

        // ---- Champion select ----

        private object DraftView()
        {
            if (_draft == null) return Simple("draft", Waiting);
            var draft = Draft.Read(_draft);
            if (draft.IsRandom) return Simple("draft", "none", "This mode hands out champions, so there is nothing to suggest.");

            var champions = AllChampions();
            if (champions.Found != Found.Yes) return Pending("draft", champions.Found);
            var all = champions.Value;
            if (!TryTier(out var tier)) return Simple("draft", Waiting);
            var standings = Standings(all, tier);
            if (standings.Found != Found.Yes) return Pending("draft", standings.Found);
            var book = standings.Value;

            var role = _role ?? draft.Role;
            var lanes = Draft.GuessRoles(draft.Enemies, book.Roles);
            var opponent = all.Find(FindOpponent(draft, lanes, role));
            var locked = all.Find(draft.Locked);
            var mode = locked != null ? Counter : _mode ?? (opponent == null ? Blind : Counter);
            var isBlind = mode == Blind;
            var pool = Pool(_me);
            var lane = AskLane(opponent, locked, isBlind, role, book, all);

            return new
            {
                type = "live", phase = "draft", state = Ready, role, mode,
                opponent = Face(all, opponent),
                enemies = draft.Enemies.Select(e => new
                {
                    face = Face(all, all.Find(e.Champion)), role = lanes.TryGetValue(e.Champion, out var r) ? r : null
                }).Where(e => e.face != null).OrderBy(e => System.Array.IndexOf(Roles.All, e.role)).ToList(),
                lane = (locked == null && isBlind) || opponent == null || role == null ? null
                    : lane.Found == Found.Waiting ? Waiting : lane.Found == Found.Yes ? Ready : Failed,
                locked = locked == null ? null : LockedView(all, locked, opponent, role, book.Rank, lane),
                picks = role == null || locked != null || lane.Found == Found.Waiting || pool.Found == Found.Waiting ? new List<object>()
                    : PickAdvisor.Suggest(draft, role, opponent, lane.Value?.Against, _pickable, book.Roles, all, pool.Value, SuggestionCount, isBlind)
                        .Select(p => PickView(all, p, isBlind ? null : opponent, role, book.Rank)).ToList(),
                isChoosing = role != null && locked == null && (lane.Found == Found.Waiting || pool.Found == Found.Waiting),
                hasPool = pool.Value != null && pool.Value.Count > 0,
                stats = StatsView(book.Rank, new[] { book.Source }.Concat(lane.Value?.Sources ?? new List<string>()),
                    (book.IsStale ? new[] { book.Source } : new string[0]).Concat(lane.Value?.Stale ?? new List<string>()))
            };
        }

        private static object Pending(string phase, Found found) =>
            found == Found.Waiting ? Simple(phase, Waiting) : Simple(phase, Failed, NoAnswer);

        /// <summary>Which ranks the numbers are for, where they come from, and which of those sites only gave what was saved earlier.</summary>
        private static object StatsView(string rank, IEnumerable<string> sources, IEnumerable<string> stale) => new
        {
            rank = rank == null ? null : StatRanks.Label(rank), sources = sources.Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList(), stale = stale.Distinct().ToList()
        };

        private int FindOpponent(Draft draft, Dictionary<int, string> lanes, string role)
        {
            if (draft.Enemies.Any(e => e.Champion == _opponent)) return _opponent;
            return role == null ? 0 : lanes.FirstOrDefault(l => l.Value == role).Key;
        }

        /// <summary>
        /// Before locking in: the opponent against everyone, which is what counter picks are compared by. Blind picks need no such table.
        /// After: this player's own champion against everyone.
        /// </summary>
        private Answer<LaneTable> AskLane(Champion opponent, Champion locked, bool isBlind, string role, StandingsBook book, Champions all)
        {
            var none = new Answer<LaneTable> { Found = Found.No };
            if (role == null) return none;
            if (locked != null) return opponent == null ? none : Lane(locked, opponent, role, book.Rank);
            if (opponent == null || isBlind) return none;
            // One site's question needs a second champion, though its answer covers all of them
            var other = all.Find(book.Roles[role].Select(s => s.Champion).FirstOrDefault(id => id != opponent.Id));
            return Lane(opponent, other, role, book.Rank);
        }

        private object LockedView(Champions all, Champion champion, Champion opponent, string role, string rank, Answer<LaneTable> lane)
        {
            Record record = null;
            if (opponent != null) lane.Value?.Against.TryGetValue(opponent.Id, out record);
            var guide = role == null ? new Answer<Matchup> { Found = Found.No } : Guide(all, champion, opponent, role, rank);
            var m = guide.Value;
            return new
            {
                face = Face(all, champion), against = RecordView(record), verdict = Verdict(record),
                tip = string.IsNullOrEmpty(m?.Tip) ? null : m.Tip,
                early = opponent == null ? null : Edge(m?.LaneWinner, champion, opponent),
                duel = opponent == null ? null : Edge(m?.DuelWinner, champion, opponent),
                setup = SetupView(m?.Setup), setupState = guide.Found == Found.Waiting ? Waiting : guide.Found == Found.Failed ? Failed : Ready
            };
        }

        private static object Pic(Named n) => n == null ? null : new { name = n.Name, icon = n.Icon, key = n.Key, count = n.Count };

        private static List<object> Pics(IEnumerable<Named> all) => all.Select(Pic).ToList();

        /// <summary>Runes, spells, items and skills laid out the way League shows them.</summary>
        private static object SetupView(Setup s) => s == null ? null : new
        {
            source = s.Source,
            runes = s.Keystone == null || s.PrimaryTree == null ? null : new
            {
                primary = new { tree = Pic(s.PrimaryTree), keystone = Pic(s.Keystone), runes = Pics(s.Primary) },
                secondary = s.SecondaryTree == null ? null : new { tree = Pic(s.SecondaryTree), runes = Pics(s.Secondary) },
                shards = Pics(s.Shards)
            },
            spells = Pics(s.Spells), start = Pics(s.Start), core = Pics(s.Core), boots = Pic(s.Boots), skills = Pics(s.Skills)
        };

        /// <summary>One word for a matchup. Small samples are pulled towards even first.</summary>
        private static string Verdict(Record record)
        {
            const double prior = 100, clear = .015;
            if (record == null) return null;
            var edge = (record.Wins + prior / 2) / (record.Games + prior) - .5;
            return edge >= clear ? "favored" : edge <= -clear ? "hard" : "even";
        }

        /// <summary>Who OP.GG says is ahead, seen from this champion's side. Null when it did not say.</summary>
        private static string Edge(string winner, Champion champion, Champion opponent) =>
            string.IsNullOrEmpty(winner) ? null : winner == champion.Name ? "ahead" : winner == opponent.Name ? "behind" : winner == "EVEN" ? "even" : null;

        private object PickView(Champions all, Suggestion p, Champion opponent, string role, string rank) => new
        {
            face = Face(all, p.Champion), tier = p.Standing.Tier, verdict = Verdict(p.Lane),
            early = opponent == null ? null : Edge(Guide(all, p.Champion, opponent, role, rank).Value?.LaneWinner, p.Champion, opponent),
            lane = RecordView(p.Lane), overall = new { games = p.Standing.Games, percent = Percent(p.Standing.WinRate) },
            hardest = p.Hardest == null ? null : new { name = p.Hardest.Name, games = p.HardestRecord.Games, percent = Percent(p.HardestRecord.WinRate) },
            mine = RecordView(p.Mine), reasons = p.Reasons
        };

        // ---- The running game ----

        private object GameView()
        {
            if (_game == null) return Simple("game", Waiting, "Your game is still loading.");
            if (_game.Map("gameData").Text("gameMode") == "CHERRY") return Simple("game", "none", "Arena is not covered here.");
            var champions = AllChampions();
            if (champions.Found != Found.Yes) return Pending("game", champions.Found);
            var all = champions.Value;

            var players = _game.Items("allPlayers").Select(p => GamePlayer.Read(p, all)).ToList();
            var active = _game.Map("activePlayer");
            var me = players.FirstOrDefault(p => p.Is(active.Text("riotId")));
            var opponent = me?.Role == null ? null : players.FirstOrDefault(p => p.Team != me.Team && p.Role == me.Role);
            var myTeam = me?.Team ?? "ORDER";
            // The lane waits until the account's rank is known, so it is not asked for twice
            var hasLane = me?.Champion != null && opponent?.Champion != null && TryTier(out _);
            TryTier(out var tier);
            var rank = StatRanks.Ladder(tier)[0];
            var table = hasLane ? Lane(me.Champion, opponent.Champion, me.Role, rank) : new Answer<LaneTable> { Found = Found.No };
            return new
            {
                type = "live", phase = "game", state = Ready,
                teams = players.GroupBy(p => p.Team).OrderBy(t => t.Key == myTeam ? 0 : 1).Select(t => new
                {
                    name = me == null ? (t.Key == "ORDER" ? "Blue team" : "Red team") : t.Key == myTeam ? "Your team" : "Enemy team",
                    players = t.OrderBy(p => p.RoleOrder).Select(p => PlayerView(all, p, p == me, p == opponent)).ToList()
                }).ToList(),
                opponent = Face(all, opponent?.Champion),
                lane = hasLane ? LockedView(all, me.Champion, opponent.Champion, me.Role, rank, table) : null,
                stats = StatsView(hasLane ? rank : null, new[] { "OP.GG" }.Concat(table.Value?.Sources ?? new List<string>()), table.Value?.Stale ?? new List<string>())
            };
        }

        private object PlayerView(Champions all, GamePlayer p, bool isMe, bool isOpponent)
        {
            var person = new Person { Name = p.Name, Tag = p.Tag, Server = _me?.Server ?? "" };
            var profile = p.IsBot ? new Answer<Profile> { Found = Found.No } : ProfileOf(person);
            Record champion = null;
            if (p.Champion != null) profile.Value?.Champions.TryGetValue(p.Champion.Id, out champion);
            return new
            {
                face = Face(all, p.Champion), champion = p.ChampionName, isMe, isOpponent, isBot = p.IsBot,
                // League itself hides some names. Those stay hidden here and are never looked up.
                name = p.IsHidden ? null : p.Name, tag = p.IsHidden ? null : p.Tag,
                score = p.Score,
                state = profile.Found == Found.Waiting ? Waiting : profile.Found == Found.Failed ? Failed : profile.Found == Found.Yes ? Ready : "none",
                rank = profile.Value == null ? null : new
                {
                    tier = profile.Value.Tier, division = profile.Value.Division, points = profile.Value.Points,
                    streak = profile.Value.IsOnStreak, record = RecordView(profile.Value.Solo)
                },
                record = RecordView(champion),
                kda = champion == null || champion.Deaths <= 0 ? 0 : System.Math.Round((champion.Kills + champion.Assists) / champion.Deaths, 1)
            };
        }

        /// <summary>One row of the running game's own scoreboard.</summary>
        private sealed class GamePlayer
        {
            private const string ChampionKey = "game_character_displayname_";
            public string Name, Tag, Team, Role, ChampionName, Score;
            public Champion Champion;
            public bool IsBot;

            public bool IsHidden => !IsBot && (Name.Length == 0 || Tag.Length == 0);
            public int RoleOrder => Role == null ? Roles.All.Length : System.Array.IndexOf(Roles.All, Role);
            public bool Is(string riotId) => !IsHidden && riotId == $"{Name}#{Tag}";

            public static GamePlayer Read(Dictionary<string, object> p, Champions all)
            {
                var raw = p.Text("rawChampionName");
                var file = raw.StartsWith(ChampionKey, System.StringComparison.Ordinal) ? raw.Substring(ChampionKey.Length) : raw;
                var champion = all.Find(file) ?? all.Find(p.Text("championName"));
                var scores = p.Map("scores");
                return new GamePlayer
                {
                    Name = p.Text("riotIdGameName"), Tag = p.Text("riotIdTagLine"), Team = p.Text("team"),
                    Role = Roles.FromLeague(p.Text("position")), Champion = champion, ChampionName = champion?.Name ?? p.Text("championName"),
                    Score = $"{scores.Whole("kills")} / {scores.Whole("deaths")} / {scores.Whole("assists")}", IsBot = p.Flag("isBot")
                };
            }
        }
    }
}
