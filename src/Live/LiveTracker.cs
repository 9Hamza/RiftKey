using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>
    /// Follows League from champion select into the game and tells the page what to show.
    /// Nothing is asked from the internet until the player opens the Live page.
    /// </summary>
    internal sealed partial class LiveTracker
    {
        private static readonly HashSet<string> GamePhases = new HashSet<string> { "GameStart", "InProgress", "Reconnect" };
        private static readonly TimeSpan ListsKeep = TimeSpan.FromHours(6), ProfileKeep = TimeSpan.FromMinutes(40);

        private readonly ILeagueClient _league;
        private readonly IStats _stats;
        private readonly Action<object> _post;
        private readonly Lookups _lookups;
        private readonly Func<Person, string> _tierOf;

        // What League said last
        private string _phase = "";
        private Dictionary<string, object> _draft, _game;
        private HashSet<int> _pickable;
        private Person _me;

        // What the player changed by hand, for this champion select only
        private string _role, _mode;
        private int _opponent;

        private const int SilentPollsAllowed = 3;
        private int _silentPolls;
        private bool _isOpen, _isPolling;
        private string _shown;

        /// <summary><paramref name="tierOf"/> gives the rank RiftKey already knows for an account, or null.</summary>
        public LiveTracker(ILeagueClient league, IStats stats, Log log, Action<object> post, Func<Person, string> tierOf = null)
        {
            _tierOf = tierOf;
            _league = league;
            _stats = stats;
            _post = post;
            // The key can hold a player's name, which has no place in the log
            _lookups = new Lookups((key, ex) => log.Write($"Could not look up {key.Split(' ')[0]}: {ex.GetBaseException().Message}"));
            _lookups.Arrived += () =>
            {
                // Nobody waits for this one, so an error here would otherwise close the whole app
                try { Show(); }
                catch (Exception ex) { log.Error("Could not show the live page", ex); }
            };
        }

        private bool IsDraft => _phase == "ChampSelect";
        private bool IsGame => GamePhases.Contains(_phase);

        public async Task SetOpenAsync(bool open)
        {
            _isOpen = open;
            _shown = null;
            Show();
            if (open) await PollAsync();
        }

        public void ChooseRole(string role)
        {
            if (!Roles.All.Contains(role)) return;
            _role = role;
            _opponent = 0;
            Show();
        }

        public void ChooseOpponent(int champion)
        {
            _opponent = champion;
            Show();
        }

        /// <summary>Counter picks or blind picks. Until the player chooses, it follows whether the lane opponent has shown.</summary>
        public void ChooseMode(string mode)
        {
            if (mode != Counter && mode != Blind) return;
            _mode = mode;
            Show();
        }

        /// <summary>Asks League what is going on. Safe to call while an earlier call is still running.</summary>
        public async Task PollAsync()
        {
            if (_isPolling) return;
            _isPolling = true;
            try
            {
                bool wasOpen;
                do
                {
                    wasOpen = _isOpen;
                    var phase = await ReadPhaseAsync();
                    if (phase != _phase) Forget(phase);
                    if (_isOpen && (IsDraft || IsGame)) await ReadMoreAsync();
                }
                while (_isOpen && !wasOpen); // opened meanwhile, and that call could not start its own
            }
            finally { _isPolling = false; }
            Show();
        }

        /// <summary>One missed answer, or a client closed to save memory in a game, does not mean the game is over.</summary>
        private async Task<string> ReadPhaseAsync()
        {
            var phase = await _league.GetPhaseAsync();
            if (phase == null) return ++_silentPolls < SilentPollsAllowed ? _phase : "";
            _silentPolls = 0;
            if (phase.Length > 0 || !IsGame) return phase;
            return await _league.GetGameAsync() == null ? "" : _phase;
        }

        private void Forget(string phase)
        {
            var isSameGame = IsGame && GamePhases.Contains(phase);
            _phase = phase;
            if (isSameGame) return;
            _draft = _game = null;
            _pickable = null;
            _me = null; // another account may sign in between games
            _role = _mode = null;
            _opponent = 0;
        }

        private async Task ReadMoreAsync()
        {
            var me = _me == null ? _league.GetMeAsync() : Task.FromResult(_me);
            if (IsDraft)
            {
                var pickable = _league.GetPickableAsync();
                _draft = await _league.GetChampSelectAsync();
                _pickable = await pickable;
            }
            // The game stops answering for a moment now and then, so keep what it said before
            else _game = await _league.GetGameAsync() ?? _game;
            _me = await me;
        }

        private void Show()
        {
            object view;
            if (!_isOpen || (!IsDraft && !IsGame)) view = Simple(IsDraft ? "draft" : IsGame ? "game" : _phase.Length > 0 ? "idle" : "closed");
            else view = IsDraft ? DraftView() : GameView();
            var json = Json.Compact(view);
            if (json == _shown) return;
            _shown = json;
            _post(view);
        }

        private static object Simple(string phase, string state = "none", string note = null) => new { type = "live", phase, state, note };

        // ---- Things that have to be looked up first ----

        private Answer<Champions> AllChampions() => _lookups.Get("champions", ListsKeep, _stats.GetChampionsAsync);

        private Answer<StandingsBook> Standings(Champions all, string tier) =>
            _lookups.Get("standings " + tier.ToLowerInvariant(), ListsKeep, () => _stats.GetStandingsAsync(all, tier));

        /// <summary>The champion against everyone in its lane.</summary>
        private Answer<LaneTable> Lane(Champion champion, Champion other, string role, string rank) =>
            _lookups.Get($"lane {champion.Id} {other?.Id} {role} {rank}", ListsKeep, () => _stats.GetLaneAsync(champion, other, role, rank));

        /// <summary>The champion against one opponent, or with no opponent just what to bring.</summary>
        private Answer<Matchup> Guide(Champions all, Champion champion, Champion opponent, string role, string rank) =>
            _lookups.Get($"guide {champion.Id} {opponent?.Id} {role} {rank}", ListsKeep, () => _stats.GetMatchupAsync(champion, opponent, role, rank, all.Version));

        private Answer<Dictionary<int, Record>> Pool(Person person) =>
            person == null || !person.IsKnown ? new Answer<Dictionary<int, Record>> { Found = Found.No }
                : _lookups.Get("pool " + person.Key, ProfileKeep, () => _stats.GetPoolAsync(person));

        /// <summary>
        /// The rank of the account that is playing: the one on its RiftKey card when there is one, else what OP.GG says.
        /// False while that is still being looked up. An empty tier means unranked or unknown.
        /// </summary>
        private bool TryTier(out string tier)
        {
            tier = _tierOf?.Invoke(_me);
            if (!string.IsNullOrEmpty(tier)) return true;
            var profile = ProfileOf(_me);
            tier = profile.Value?.Tier ?? "";
            return profile.Found != Found.Waiting;
        }

        private Answer<Profile> ProfileOf(Person person) =>
            person == null || !person.IsKnown ? new Answer<Profile> { Found = Found.No }
                : _lookups.Get("profile " + person.Key, ProfileKeep, () => _stats.GetProfileAsync(person));

        private static object Face(Champions all, Champion c) =>
            c == null ? null : new { id = c.Id, name = c.Name, icon = OpGg.IconUrl(all.Version, c) };

        private static object RecordView(Record r) => r == null ? null : new { games = r.Games, percent = Percent(r.WinRate) };

        private static double Percent(double share) => Math.Round(share * 100, 1);
    }
}
