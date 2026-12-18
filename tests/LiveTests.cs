using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace RiftKey.Tests
{
    public class LiveTests : IDisposable
    {
        private const int Ahri = 103, Zed = 238, Galio = 3, Vex = 711, Malphite = 54, Amumu = 32, LeeSin = 64, Jinx = 222, Vladimir = 8, Talon = 91;

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "riftkey-live-" + Guid.NewGuid().ToString("N"));

        public LiveTests() => Directory.CreateDirectory(_folder);
        public void Dispose() => Directory.Delete(_folder, true);

        // ---- Sample data ----

        private static string Entry(int key, string file, string name, string tags, int attack, int magic) =>
            $@"""{file}"":{{""id"":""{file}"",""key"":""{key}"",""name"":""{name}"",""tags"":[{string.Join(",", tags.Split(' ').Select(t => $"\"{t}\""))}],""info"":{{""attack"":{attack},""magic"":{magic}}}}}";

        private static readonly Champions All = Champions.Parse("16.24.1", Json.ParseObject("{\"data\":{" + string.Join(",",
            Entry(Ahri, "Ahri", "Ahri", "Mage Assassin", 3, 8), Entry(Zed, "Zed", "Zed", "Assassin", 9, 1), Entry(Galio, "Galio", "Galio", "Tank Mage", 1, 6),
            Entry(Vex, "Vex", "Vex", "Mage", 0, 10), Entry(Malphite, "Malphite", "Malphite", "Tank Mage", 5, 7), Entry(Amumu, "Amumu", "Amumu", "Tank Support", 2, 8),
            Entry(LeeSin, "LeeSin", "Lee Sin", "Fighter Assassin", 8, 3), Entry(Jinx, "Jinx", "Jinx", "Marksman", 9, 4),
            Entry(Vladimir, "Vladimir", "Vladimir", "Mage Fighter", 2, 8), Entry(Talon, "Talon", "Talon", "Assassin", 9, 1),
            Entry(20, "Nunu", "Nunu & Willump", "Tank Mage", 4, 7), Entry(161, "Velkoz", "Vel'Koz", "Mage Support", 2, 10),
            Entry(36, "DrMundo", "Dr. Mundo", "Tank Fighter", 5, 6)) + "}}"));

        private static Standing In(int champion, double role, double wins = .5, int tier = 3, int games = 20000) =>
            new Standing { Champion = champion, RoleRate = role, WinRate = wins, Tier = tier, Games = games };

        private static Dictionary<string, List<Standing>> Standings() => new Dictionary<string, List<Standing>>
        {
            ["top"] = new List<Standing> { In(Malphite, .8), In(Vladimir, .3) },
            ["jungle"] = new List<Standing> { In(Amumu, .7), In(LeeSin, .95), In(Zed, .2) },
            ["mid"] = new List<Standing> { In(Ahri, .96, .51, 1), In(Zed, .67, .49, 2), In(Galio, .7, .51, 2), In(Vex, .94, .52, 2), In(Vladimir, .7, .51, 1), In(Malphite, .1), In(Talon, .25) },
            ["adc"] = new List<Standing> { In(Jinx, .99) },
            ["support"] = new List<Standing> { In(Amumu, .28) }
        };

        private static Draft DraftWith(params int[] enemies) =>
            new Draft { Role = "mid", Enemies = enemies.Select(e => new Draft.Seat { Champion = e }).ToList() };

        private static Dictionary<int, Record> Wins(params (int Champion, int Games, int Wins)[] records) =>
            records.ToDictionary(r => r.Champion, r => new Record { Games = r.Games, Wins = r.Wins });

        private static List<int> Ids(IEnumerable<Suggestion> picks) => picks.Select(p => p.Champion.Id).ToList();

        // ---- Reading OP.GG ----

        [Fact]
        public void Reads_the_short_form_OP_GG_answers_in()
        {
            var answer = OpGgText.Parse("class A: data\nclass Data: name,list,rate,flag,nothing\nclass Item: id\n\n" +
                "A(Data(\"Kai\\\"Sa (x, y)\",[Item(1),Item(-2)],0.51,true,null))").Map("data");
            Assert.Equal("Kai\"Sa (x, y)", answer.Text("name"));
            Assert.Equal(new[] { 1, -2 }, answer.Items("list").Select(i => i.Whole("id")));
            Assert.Equal(.51, answer.Number("rate"));
            Assert.True(answer.Flag("flag"));
            Assert.Null(answer["nothing"]);
        }

        [Theory]
        [InlineData("")]
        [InlineData("class A: x\n\nA(1")]
        [InlineData("class A: x\n\nA(1,2)")]
        [InlineData("class A: x\n\nB(1)")]
        [InlineData("A(\"never ends")]
        [InlineData("<html></html>")]
        public void Broken_answers_are_refused(string text) => Assert.Throws<FormatException>(() => OpGgText.Parse(text));

        [Fact]
        public void Endless_nesting_is_refused() => Assert.Throws<FormatException>(() => OpGgText.Parse(new string('[', 100000)));

        [Fact]
        public void Reads_a_player()
        {
            var p = OpGg.ReadProfile(OpGgText.Parse("class R: data\nclass Data: summoner\nclass Summoner: league_stats,most_champions\n" +
                "class LeagueStat: game_type,tier_info,win,lose,is_hot_streak\nclass TierInfo: tier,division,lp\nclass Most: champion_stats\nclass C: id,play,win,kill,death,assist\n\n" +
                "R(Data(Summoner([LeagueStat(\"FLEXRANKED\",TierInfo(\"GOLD\",2,97),14,11,false),LeagueStat(\"SOLORANKED\",TierInfo(\"EMERALD\",3,47),89,93,true)],Most([C(268,39,13,129,285,214)]))))"));
            Assert.Equal(("EMERALD", 3, 47, 182, 89, true), (p.Tier, p.Division, p.Points, p.Solo.Games, p.Solo.Wins, p.IsOnStreak));
            Assert.Equal(13, p.Champions[268].Wins);
        }

        [Fact]
        public void A_player_who_never_ranked_is_fine()
        {
            var p = OpGg.ReadProfile(OpGgText.Parse("class R: data\nclass Data: summoner\nclass Summoner: league_stats,most_champions\n\nR(Data(Summoner([],null)))"));
            Assert.Equal("", p.Tier);
            Assert.Empty(p.Champions);
        }

        [Fact]
        public void Tips_lose_their_dashes_but_keep_their_words()
        {
            var m = OpGg.ReadMatchup(Json.ParseObject("{\"data\":{\"opponent_champion_tip\":\"Use (W) – (E)-(Q). A one-sided fight\"}}"));
            Assert.Equal("Use (W), (E), (Q). A one sided fight", m.Tip);
        }

        [Fact]
        public void Service_answers_come_plain_or_as_a_stream()
        {
            const string ok = "{\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"hi\"}]}}", gone = "{\"error\":{\"message\":\"Summoner not found\"}}";
            Assert.Equal("hi", OpGg.ReadAnswer(ok, null));
            Assert.Equal("hi", OpGg.ReadAnswer("event: message\ndata: " + ok + "\n\n", null));
            Assert.Null(OpGg.ReadAnswer(gone, "Summoner not found"));
            Assert.Throws<FormatException>(() => OpGg.ReadAnswer(gone, null));
            Assert.Throws<FormatException>(() => OpGg.ReadAnswer("Bad gateway", null));
        }

        [Theory]
        [InlineData("Vel'Koz", "VELKOZ")]
        [InlineData("Nunu & Willump", "NUNU_WILLUMP")]
        [InlineData("Dr. Mundo", "DR_MUNDO")]
        [InlineData("Lee Sin", "LEE_SIN")]
        public void Champion_names_match_what_OP_GG_expects(string name, string question) => Assert.Equal(question, All.Find(name).Question);

        [Fact]
        public void Only_Riots_pictures_may_be_loaded()
        {
            Assert.True(OpGg.IsIconUrl(OpGg.IconUrl("16.24.1", All.Find(Ahri))));
            Assert.False(OpGg.IsIconUrl("https://ddragon.leagueoflegends.com.evil.example/cdn/x.png"));
            Assert.False(OpGg.IsIconUrl("https://evil.example/cdn/x.png"));
        }

        // ---- Champion select ----

        [Fact]
        public void Reads_champion_select()
        {
            var draft = Draft.Read(Json.ParseObject(@"{""localPlayerCellId"":2,""benchEnabled"":false,
                ""myTeam"":[{""cellId"":1,""championId"":64,""championPickIntent"":0,""assignedPosition"":""jungle""},
                            {""cellId"":2,""championId"":3,""assignedPosition"":""middle""},{""cellId"":3,""championId"":0,""championPickIntent"":222,""assignedPosition"":""bottom""}],
                ""theirTeam"":[{""cellId"":5,""championId"":238,""assignedPosition"":""""},{""cellId"":6,""championId"":0}],
                ""bans"":{""myTeamBans"":[103],""theirTeamBans"":[0]},
                ""actions"":[[{""type"":""ban"",""actorCellId"":6,""championId"":54,""completed"":true},{""type"":""ban"",""actorCellId"":7,""championId"":8,""completed"":false}],
                             [{""type"":""pick"",""actorCellId"":2,""championId"":3,""completed"":false}]]}"));
            Assert.Equal("mid", draft.Role);
            Assert.Equal(0, draft.Locked); // only hovering
            Assert.Equal(LeeSin, Assert.Single(draft.Allies).Champion);
            Assert.Equal(Zed, Assert.Single(draft.Enemies).Champion);
            Assert.Superset(new HashSet<int> { Ahri, Malphite, LeeSin, Zed, Jinx }, draft.Taken);
            Assert.DoesNotContain(Vladimir, draft.Taken); // that ban was never confirmed
            Assert.DoesNotContain(Galio, draft.Taken);    // my own hover stays in the list
        }

        [Fact]
        public void Knows_what_I_locked_in()
        {
            var draft = Draft.Read(Json.ParseObject(@"{""localPlayerCellId"":0,""myTeam"":[{""cellId"":0,""championId"":3}],""actions"":[[{""type"":""pick"",""actorCellId"":0,""championId"":3,""completed"":true}]]}"));
            Assert.Equal(Galio, draft.Locked);
            Assert.Null(draft.Role);
        }

        [Fact]
        public void An_empty_session_is_fine() => Assert.Empty(Draft.Read(new Dictionary<string, object>()).Enemies);

        [Fact]
        public void Works_out_enemy_lanes_together()
        {
            // Amumu alone is a jungler, but Lee Sin needs that spot more
            Assert.Equal("jungle", Draft.GuessRoles(DraftWith(Amumu).Enemies, Standings())[Amumu]);
            var lanes = Draft.GuessRoles(DraftWith(Amumu, LeeSin, Zed, Malphite, Jinx).Enemies, Standings());
            Assert.Equal(("support", "jungle", "mid", "top", "adc"), (lanes[Amumu], lanes[LeeSin], lanes[Zed], lanes[Malphite], lanes[Jinx]));
        }

        [Fact]
        public void The_lane_opponent_counts_most()
        {
            // Vex has the best record overall, but Galio is the one who beats Zed
            var zed = Wins((Vex, 1000, 530), (Galio, 1000, 440), (Ahri, 1000, 500), (Vladimir, 1000, 500));
            var picks = PickAdvisor.Suggest(DraftWith(Zed), "mid", All.Find(Zed), zed, null, Standings(), All, null, 5);
            Assert.Equal(Galio, picks[0].Champion.Id);
            Assert.Equal(.56, picks[0].Lane.WinRate, 3);
        }

        [Fact]
        public void A_lucky_handful_of_games_does_not_win()
        {
            var zed = Wins((Talon, 10, 0), (Galio, 2000, 900));
            Assert.Equal(Galio, PickAdvisor.Suggest(DraftWith(Zed), "mid", All.Find(Zed), zed, null, Standings(), All, null, 5)[0].Champion.Id);
        }

        [Fact]
        public void The_enemy_team_breaks_a_close_call()
        {
            var even = Wins((Vex, 2000, 1000), (Talon, 2000, 1000), (Galio, 2000, 1000));
            var draft = DraftWith(Zed, Malphite, Amumu);
            var picks = PickAdvisor.Suggest(draft, "mid", All.Find(Zed), even, new HashSet<int> { Talon, Vladimir }, Standings(), All, null, 5);
            Assert.Equal(new[] { Vladimir, Talon }, Ids(picks)); // an assassin into two tanks is a bad idea
            Assert.DoesNotContain("Can wear down their tanks", picks[0].Reasons); // and Vladimir is no tank killer
        }

        [Fact]
        public void Leaves_out_what_cannot_be_picked()
        {
            var draft = DraftWith(Zed);
            draft.Taken.UnionWith(new[] { Zed, Ahri });
            Assert.Equal(new[] { Vex }, Ids(PickAdvisor.Suggest(draft, "mid", null, null, new HashSet<int> { Vex, Ahri, Zed }, Standings(), All, null, 5)));
        }

        [Fact]
        public void My_own_record_helps()
        {
            var mine = new Dictionary<int, Record> { [Talon] = new Record { Games = 60, Wins = 42 } };
            int Place(Dictionary<int, Record> pool) => Ids(PickAdvisor.Suggest(DraftWith(), "mid", null, null, null, Standings(), All, pool, 9)).IndexOf(Talon);
            Assert.True(Place(mine) < Place(null));
            Assert.Equal(60, PickAdvisor.Suggest(DraftWith(), "mid", null, null, null, Standings(), All, mine, 9).Single(p => p.Champion.Id == Talon).Mine.Games);
        }

        [Fact]
        public void A_champion_tried_a_few_times_is_not_part_of_my_pool()
        {
            var tried = new Dictionary<int, Record> { [Talon] = new Record { Games = 3, Wins = 3 } };
            Assert.Null(PickAdvisor.Suggest(DraftWith(), "mid", null, null, null, Standings(), All, tried, 9).Single(p => p.Champion.Id == Talon).Mine);
        }

        // ---- Blind picks ----

        /// <summary>Vex wins more overall but loses hard to Zed, whom everyone plays. Galio has no lane like that.</summary>
        private static Dictionary<string, List<Standing>> BlindField()
        {
            var field = Standings();
            Standing Mid(int champion) => field["mid"].Single(s => s.Champion == champion);
            Mid(Zed).PickRate = .12;
            Mid(Ahri).PickRate = .01;
            Mid(Vex).PickRate = Mid(Galio).PickRate = .05;
            Mid(Vex).Worst[Zed] = new Record { Games = 4000, Wins = 1600 };
            Mid(Vex).Worst[Ahri] = new Record { Games = 4000, Wins = 1200 }; // worse still, but hardly anyone picks Ahri
            Mid(Galio).Worst[Zed] = new Record { Games = 4000, Wins = 1960 };
            return field;
        }

        private static readonly HashSet<int> VexOrGalio = new HashSet<int> { Vex, Galio };

        [Fact]
        public void A_blind_pick_avoids_the_lane_it_is_likely_to_lose()
        {
            var counter = PickAdvisor.Suggest(DraftWith(), "mid", null, null, VexOrGalio, BlindField(), All, null, 5);
            Assert.Equal(Vex, counter[0].Champion.Id); // by strength alone Vex is the better pick

            var blind = PickAdvisor.Suggest(DraftWith(), "mid", null, null, VexOrGalio, BlindField(), All, null, 5, true);
            Assert.Equal(new[] { Galio, Vex }, Ids(blind));
            Assert.Equal("Zed", blind[1].Hardest.Name); // the common one, not the rare one that is worse
            Assert.Equal(.4, blind[1].HardestRecord.WinRate, 3);
            Assert.Contains("Few bad lanes", blind[0].Reasons);
            Assert.DoesNotContain("Few bad lanes", blind[1].Reasons);
            Assert.All(blind, p => Assert.Null(p.Lane));
        }

        [Fact]
        public void A_blind_pick_is_a_usual_pick_for_the_role()
        {
            var field = BlindField();
            field["mid"].Single(s => s.Champion == Talon).PickRate = .002; // strong on paper, but hardly anyone plays it there
            field["mid"].Single(s => s.Champion == Talon).WinRate = .56;
            Assert.DoesNotContain(Talon, Ids(PickAdvisor.Suggest(DraftWith(), "mid", null, null, null, field, All, null, 9, true)));
            Assert.Contains(Talon, Ids(PickAdvisor.Suggest(DraftWith(), "mid", null, null, null, field, All, null, 9)));
        }

        [Fact]
        public void A_banned_champion_is_no_risk_to_a_blind_pick()
        {
            var draft = DraftWith();
            draft.Taken.Add(Zed);
            var blind = PickAdvisor.Suggest(draft, "mid", null, null, VexOrGalio, BlindField(), All, null, 5, true);
            Assert.Equal(Vex, blind[0].Champion.Id);
            Assert.Null(blind[0].Hardest);
        }

        [Fact]
        public void A_blind_pick_leans_on_what_both_teams_have()
        {
            // Three magic champions on my team: the physical pick is the one the team is missing
            var draft = DraftWith();
            draft.Allies = new[] { Vex, Ahri, Amumu }.Select(c => new Draft.Seat { Champion = c }).ToList();
            var blind = PickAdvisor.Suggest(draft, "mid", null, null, new HashSet<int> { Talon, Malphite }, Standings(), All, null, 5, true);
            Assert.Equal(Talon, blind[0].Champion.Id);
            Assert.Contains("Adds the physical damage your team lacks", blind[0].Reasons);
        }

        // ---- Remembering answers ----

        [Fact]
        public async Task Asks_once_and_tries_again_after_a_failure()
        {
            var now = new DateTime(2026, 12, 17);
            int asked = 0, failed = 0;
            var lookups = new Lookups((_, __) => failed++, () => now);
            Task<string> Load() { asked++; return asked == 1 ? Task.FromException<string>(new IOException("no internet")) : Task.FromResult("yes"); }
            Answer<string> Get() => lookups.Get("key", TimeSpan.FromMinutes(5), Load);

            Assert.Equal(Found.Failed, Get().Found);
            Assert.Equal(Found.Failed, Get().Found);
            Assert.Equal((1, 1), (asked, failed));
            now = now.AddSeconds(30);
            Assert.Equal("yes", Get().Value);
            Assert.Equal("yes", Get().Value);
            Assert.Equal(2, asked);
            now = now.AddMinutes(6);
            Get();
            Assert.Equal(3, asked);
            await Task.CompletedTask;
        }

        // ---- Following League ----

        private sealed class FakeLeague : ILeagueClient
        {
            public string Phase = "";
            public Dictionary<string, object> Draft, Game;
            public Task<string> GetPhaseAsync() => Task.FromResult(Phase);
            public Task<Dictionary<string, object>> GetChampSelectAsync() => Task.FromResult(Draft);
            public Task<HashSet<int>> GetPickableAsync() => Task.FromResult<HashSet<int>>(null);
            public Task<Person> GetMeAsync() => Task.FromResult(new Person { Name = "Me", Tag = "1", Server = "EUW" });
            public Task<Dictionary<string, object>> GetGameAsync() => Task.FromResult(Game);
        }

        private sealed class FakeStats : IStats
        {
            public int Asked;
            public bool IsDown, AreProfilesDown;
            public string TierAsked, RankAsked, Tip = "";
            public Dictionary<int, Record> Pool;
            public readonly List<string> People = new List<string>();
            private Task<T> Answer<T>(T value)
            {
                Asked++;
                return IsDown ? Task.FromException<T>(new IOException("down")) : Task.FromResult(value);
            }
            public Task<Champions> GetChampionsAsync() => Answer(All);
            public Task<StandingsBook> GetStandingsAsync(Champions champions, string tier)
            {
                TierAsked = tier;
                return Answer(new StandingsBook { Roles = Standings(), Rank = StatRanks.Ladder(tier)[0], Source = "u.gg" });
            }
            public Task<LaneTable> GetLaneAsync(Champion champion, Champion other, string role, string rank)
            {
                RankAsked = rank;
                return Answer(new LaneTable { Against = { [other?.Id ?? 0] = new Record { Games = 100, Wins = 50 } }, Sources = { "u.gg", "Lolalytics" }, Stale = { "Lolalytics" } });
            }
            public Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role, string rank, string version) => Answer(new Matchup
            {
                LaneWinner = opponent?.Name ?? "", Tip = Tip, Setup = new Setup
                {
                    Source = "OP.GG, for this exact matchup", PrimaryTree = new Named { Name = "Resolve" }, Keystone = new Named { Name = "Aftershock", Icon = "k.png" },
                    Primary = { new Named { Name = "Shield Bash" } }, Shards = { new Named { Name = "Health" } }, Spells = { new Named { Name = "Flash" }, new Named { Name = "Teleport" } },
                    Start = { new Named { Name = "Health Potion", Count = 2 } }, Core = { new Named { Name = "Hollow Radiance" } }, Boots = new Named { Name = "Mercury's Treads" },
                    Skills = { new Named { Key = "Q", Name = "Winds of War" } }
                }
            });
            public Task<Dictionary<int, Record>> GetPoolAsync(Person person) => Answer(Pool);
            public Task<Profile> GetProfileAsync(Person person) { People.Add(person.Name); if (AreProfilesDown) return Task.FromException<Profile>(new IOException("down")); return Answer(new Profile { Tier = "GOLD", Division = 2 }); }
        }

        private (LiveTracker Live, FakeLeague League, FakeStats Stats, List<Dictionary<string, object>> Shown) Track(Func<Person, string> tierOf = null)
        {
            var league = new FakeLeague();
            var stats = new FakeStats();
            var shown = new List<Dictionary<string, object>>();
            var live = new LiveTracker(league, stats, new Log(new AppPaths(_folder, _folder)), m => shown.Add(Json.ParseObject(Json.Compact(m))), tierOf);
            return (live, league, stats, shown);
        }

        [Fact]
        public async Task One_missed_answer_keeps_what_I_chose()
        {
            var (live, league, _, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(ZedDraft);
            await live.SetOpenAsync(true);
            live.ChooseRole("jungle");
            league.Phase = null;
            await live.PollAsync();
            await live.PollAsync();
            Assert.Equal("jungle", shown.Last().Text("role"));
            await live.PollAsync();
            Assert.Equal("closed", shown.Last().Text("phase"));
        }

        [Fact]
        public async Task The_game_stays_when_the_client_closes_itself()
        {
            var (live, league, _, shown) = Track();
            league.Phase = "InProgress";
            league.Game = Game();
            await live.SetOpenAsync(true);
            league.Phase = "";
            await live.PollAsync();
            Assert.Equal("game", shown.Last().Text("phase"));
            league.Game = null;
            await live.PollAsync();
            Assert.Equal("closed", shown.Last().Text("phase"));
        }

        [Fact]
        public async Task An_error_while_showing_an_answer_is_logged_not_fatal()
        {
            var league = new FakeLeague { Phase = "ChampSelect", Draft = Json.ParseObject(ZedDraft) };
            var slow = new TaskCompletionSource<Champions>();
            var isBroken = false;
            var live = new LiveTracker(league, new SlowStats(slow.Task), new Log(new AppPaths(_folder, _folder)),
                _ => { if (isBroken) throw new InvalidOperationException("window is gone"); });
            await live.SetOpenAsync(true);
            isBroken = true;
            slow.SetException(new IOException("down"));
            for (var i = 0; i < 100 && !Log().Contains("window is gone"); i++) await Task.Delay(10);
            Assert.Contains("window is gone", Log());
        }

        private sealed class SlowStats : IStats
        {
            private readonly Task<Champions> _champions;
            public SlowStats(Task<Champions> champions) { _champions = champions; }
            public Task<Champions> GetChampionsAsync() => _champions;
            public Task<StandingsBook> GetStandingsAsync(Champions champions, string tier) => throw new NotSupportedException();
            public Task<LaneTable> GetLaneAsync(Champion champion, Champion other, string role, string rank) => throw new NotSupportedException();
            public Task<Matchup> GetMatchupAsync(Champion champion, Champion opponent, string role, string rank, string version) => throw new NotSupportedException();
            public Task<Profile> GetProfileAsync(Person person) => throw new NotSupportedException();
            public Task<Dictionary<int, Record>> GetPoolAsync(Person person) => throw new NotSupportedException();
        }

        [Fact]
        public void The_window_comes_back_where_it_was()
        {
            var file = Path.Combine(_folder, "window.txt");
            Assert.Null(WindowPlace.Read(file));
            new WindowPlace(new System.Drawing.Rectangle(-1500, 40, 1280, 720), true).Write(file);
            var place = WindowPlace.Read(file);
            Assert.Equal((-1500, 40, 1280, 720, true), (place.Bounds.X, place.Bounds.Y, place.Bounds.Width, place.Bounds.Height, place.IsMaximized));
            Assert.True(place.IsReachableOn(new System.Drawing.Rectangle(-1920, 0, 1920, 1080)));
            Assert.False(place.IsReachableOn(new System.Drawing.Rectangle(0, 0, 1920, 1080)));
            File.WriteAllText(file, "what is this");
            Assert.Null(WindowPlace.Read(file));
        }

        private const string ZedDraft = @"{""localPlayerCellId"":0,""myTeam"":[{""cellId"":0,""championId"":0,""assignedPosition"":""middle""}],""theirTeam"":[{""cellId"":5,""championId"":238}]}";

        private static string Player(string team, string position, string champion, string name, string tag) =>
            $@"{{""team"":""{team}"",""position"":""{position}"",""rawChampionName"":""game_character_displayname_{champion}"",""riotIdGameName"":""{name}"",""riotIdTagLine"":""{tag}"",""scores"":{{""kills"":1,""deaths"":2,""assists"":3}}}}";

        private static Dictionary<string, object> Game(string mode = "CLASSIC") => Json.ParseObject(
            $@"{{""activePlayer"":{{""riotId"":""Me#1""}},""gameData"":{{""gameMode"":""{mode}""}},""allPlayers"":[{Player("ORDER", "MIDDLE", "Zed", "Foe", "2")},{Player("ORDER", "TOP", "Malphite", "", "")},{Player("CHAOS", "MIDDLE", "Galio", "Me", "1")}]}}");

        [Fact]
        public async Task Nothing_leaves_this_PC_until_the_page_is_opened()
        {
            var (live, league, stats, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(ZedDraft);
            await live.PollAsync();
            Assert.Equal("draft", shown.Last().Text("phase"));
            Assert.Equal(0, stats.Asked);

            await live.SetOpenAsync(true);
            Assert.Equal("ready", shown.Last().Text("state"));
            Assert.Equal("Zed", shown.Last().Map("opponent").Text("name"));
            Assert.NotEmpty(shown.Last().Items("picks"));
        }

        private const string EmptyDraft = @"{""localPlayerCellId"":0,""myTeam"":[{""cellId"":0,""championId"":0,""assignedPosition"":""middle""}],""theirTeam"":[]}";
        private const string LockedDraft = @"{""localPlayerCellId"":0,""myTeam"":[{""cellId"":0,""championId"":3,""assignedPosition"":""middle""}],""theirTeam"":[{""cellId"":5,""championId"":238}],
            ""actions"":[[{""type"":""pick"",""actorCellId"":0,""championId"":3,""completed"":true}]]}";

        [Fact]
        public async Task Blind_picks_until_the_lane_opponent_shows_and_the_player_can_switch()
        {
            var (live, league, _, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(EmptyDraft);
            await live.SetOpenAsync(true);
            Assert.Equal("blind", shown.Last().Text("mode"));
            Assert.NotEmpty(shown.Last().Items("picks"));
            Assert.Null(shown.Last()["lane"]);

            league.Draft = Json.ParseObject(ZedDraft);
            await live.PollAsync();
            Assert.Equal("counter", shown.Last().Text("mode"));
            live.ChooseMode("blind");
            Assert.Equal("blind", shown.Last().Text("mode"));
            Assert.Null(shown.Last()["lane"]); // a blind pick does not ask about one opponent
            live.ChooseMode("nonsense");
            Assert.Equal("blind", shown.Last().Text("mode"));
            live.ChooseMode("counter");
            Assert.Equal("ready", shown.Last().Text("lane"));
        }

        [Fact]
        public async Task Stats_follow_the_rank_on_the_accounts_card()
        {
            var (live, league, stats, shown) = Track(me => me?.Name == "Me" ? "diamond" : null);
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(ZedDraft);
            await live.SetOpenAsync(true);
            Assert.Equal(("diamond", "diamond"), (stats.TierAsked, stats.RankAsked));
            Assert.Empty(stats.People); // the card already knew, so nobody was looked up
            var line = shown.Last().Map("stats");
            Assert.Equal("Diamond", line.Text("rank"));
            Assert.Equal(new[] { "u.gg", "Lolalytics" }, line.List("sources"));
            Assert.Equal(new[] { "Lolalytics" }, line.List("stale"));
        }

        [Fact]
        public async Task Without_a_card_the_rank_comes_from_the_players_profile()
        {
            var (live, league, stats, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(ZedDraft);
            await live.SetOpenAsync(true);
            Assert.Equal("GOLD", stats.TierAsked);
            Assert.Equal("Gold", shown.Last().Map("stats").Text("rank"));
        }

        [Fact]
        public async Task My_own_champions_reach_the_picks()
        {
            var (live, league, stats, shown) = Track();
            stats.Pool = new Dictionary<int, Record> { [Talon] = new Record { Games = 80, Wins = 56 } };
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(EmptyDraft);
            await live.SetOpenAsync(true);
            Assert.True(shown.Last().Flag("hasPool"));
            var talon = shown.Last().Items("picks").Single(p => p.Map("face").Text("name") == "Talon");
            Assert.Equal(80, talon.Map("mine").Whole("games"));
        }

        [Fact]
        public async Task A_locked_pick_shows_runes_build_and_skills_and_only_a_tip_worth_showing()
        {
            var (live, league, stats, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(LockedDraft);
            await live.SetOpenAsync(true);
            var locked = shown.Last().Map("locked");
            Assert.Equal("Galio", locked.Map("face").Text("name"));
            Assert.Null(locked["tip"]); // the sites had nothing specific, so nothing is shown
            var setup = locked.Map("setup");
            Assert.Equal("Aftershock", setup.Map("runes").Map("primary").Map("keystone").Text("name"));
            Assert.Equal(new[] { "Flash", "Teleport" }, setup.Items("spells").Select(s => s.Text("name")));
            Assert.Equal(2, setup.Items("start").Single().Whole("count"));
            Assert.Equal("Mercury's Treads", setup.Map("boots").Text("name"));
            Assert.Equal("Q", setup.Items("skills").Single().Text("key"));
            Assert.Equal("behind", locked.Text("early"));

            (live, league, stats, shown) = Track();
            stats.Tip = "Hold Shield of Durand until Zed lands Death Mark (R).";
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(LockedDraft);
            await live.SetOpenAsync(true);
            Assert.Equal(stats.Tip, shown.Last().Map("locked").Text("tip"));
        }

        [Fact]
        public async Task The_same_news_is_not_sent_twice()
        {
            var (live, _, _, shown) = Track();
            await live.PollAsync();
            await live.PollAsync();
            Assert.Single(shown);
        }

        [Fact]
        public async Task Choices_made_by_hand_end_with_champion_select()
        {
            var (live, league, _, shown) = Track();
            league.Phase = "ChampSelect";
            league.Draft = Json.ParseObject(ZedDraft);
            await live.SetOpenAsync(true);
            live.ChooseRole("jungle");
            Assert.Equal("jungle", shown.Last().Text("role"));
            live.ChooseRole("nonsense");
            Assert.Equal("jungle", shown.Last().Text("role"));
            league.Phase = "Lobby";
            await live.PollAsync();
            league.Phase = "ChampSelect";
            await live.PollAsync();
            Assert.Equal("mid", shown.Last().Text("role"));
        }

        [Fact]
        public async Task Shows_the_game_and_never_looks_up_a_hidden_name()
        {
            var (live, league, stats, shown) = Track();
            league.Phase = "InProgress";
            await live.SetOpenAsync(true);
            Assert.Equal("waiting", shown.Last().Text("state"));

            league.Game = Game();
            await live.PollAsync();
            var teams = shown.Last().Items("teams").ToList();
            Assert.Equal(new[] { "Your team", "Enemy team" }, teams.Select(t => t.Text("name")));
            Assert.True(teams[0].Items("players").Single().Flag("isMe"));
            Assert.True(teams[1].Items("players").Last().Flag("isOpponent"));
            Assert.Null(teams[1].Items("players").First()["name"]);
            Assert.Equal(new[] { "Foe", "Me" }, stats.People.OrderBy(n => n));
            Assert.Equal("behind", shown.Last().Map("lane").Text("early"));
        }

        [Fact]
        public async Task A_silent_moment_keeps_the_game_on_screen()
        {
            var (live, league, _, shown) = Track();
            league.Phase = "InProgress";
            league.Game = Game();
            await live.SetOpenAsync(true);
            league.Game = null;
            await live.PollAsync();
            Assert.Equal("ready", shown.Last().Text("state"));
        }

        [Fact]
        public async Task Arena_win_rates_are_never_shown()
        {
            var (live, league, stats, shown) = Track();
            league.Phase = "InProgress";
            league.Game = Game("CHERRY");
            await live.SetOpenAsync(true);
            Assert.Equal("none", shown.Last().Text("state"));
            Assert.Equal(0, stats.Asked);
        }

        [Fact]
        public async Task No_internet_is_said_plainly_and_names_stay_out_of_the_log()
        {
            var (live, league, stats, shown) = Track();
            stats.IsDown = true;
            league.Phase = "InProgress";
            league.Game = Game();
            await live.SetOpenAsync(true);
            Assert.Equal("failed", shown.Last().Text("state"));

            (live, league, stats, shown) = Track();
            stats.AreProfilesDown = true;
            league.Phase = "InProgress";
            league.Game = Game();
            await live.SetOpenAsync(true);
            Assert.Equal("failed", shown.Last().Items("teams").First().Items("players").First().Text("state"));
            Assert.Contains("profile", Log());
            Assert.DoesNotContain("Foe", Log(), StringComparison.OrdinalIgnoreCase);
        }

        private string Log()
        {
            var file = Directory.GetFiles(_folder, "*.log", SearchOption.AllDirectories).FirstOrDefault();
            return file == null ? "" : File.ReadAllText(file);
        }
    }
}
