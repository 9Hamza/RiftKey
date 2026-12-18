using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>The ranks on the account cards.</summary>
    internal sealed partial class App
    {
        private const int RankGapMs = 450;
        private static readonly TimeSpan RanksGoStale = TimeSpan.FromHours(12);

        private RankBook _rankBook;
        private IRankSource _rankSites;
        private bool _ranksRunning;
        private int _ranksDone, _ranksTotal;

        private void BuildRanks()
        {
            _rankBook = new RankBook(_paths.RanksFile, _log);
#if SANDBOX
            _rankSites = Environment.GetEnvironmentVariable("RIFTKEY_REAL_RANKS") == "1" ? (IRankSource)new RankSites(_stats, _log) : new PretendRanks();
#else
            _rankSites = new RankSites(_stats, _log);
#endif
        }

        /// <summary>Null until RiftKey has learned the account's Riot ID from a first sign in.</summary>
        internal static Person PersonOf(Account account)
        {
            var at = account.RiotId.LastIndexOf('#');
            if (at <= 0 || at == account.RiotId.Length - 1 || account.Server.Length == 0) return null;
            return new Person { Name = account.RiotId.Substring(0, at), Tag = account.RiotId.Substring(at + 1), Server = account.Server };
        }

        private object RankJob() => new { busy = _ranksRunning, done = _ranksDone, total = _ranksTotal };

        private bool NeedsRanks(Account account)
        {
            var known = _rankBook.For(account);
            return known == null || !DateTime.TryParse(known.UpdatedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var when)
                   || DateTime.UtcNow - when.ToUniversalTime() > RanksGoStale;
        }

        /// <summary>Reads what is missing or old, without asking any site to update first.</summary>
        private Task FillInRanks() => LoadRanks(false, NeedsRanks);

        /// <summary>The Refresh button: every site is told to pull fresh numbers from Riot, then read.</summary>
        private Task RefreshRanks() => LoadRanks(true, _ => true);

        private async Task LoadRanks(bool pressUpdate, Func<Account, bool> wanted)
        {
            if (_ranksRunning) return;
            var todo = _store.Accounts.Where(a => PersonOf(a) != null && wanted(a)).Select(a => a.Id).ToList();
            if (todo.Count == 0)
            {
                if (pressUpdate) Status(_store.Accounts.Count == 0 ? "Add an account first." : "Sign in to an account once so I can look up its rank.");
                return;
            }
            _ranksRunning = true;
            _ranksDone = 0;
            _ranksTotal = todo.Count;
            Push();
            var failed = 0;
            try
            {
                foreach (var id in todo)
                {
                    var account = _store.Accounts.FirstOrDefault(a => a.Id == id);
                    var who = account == null ? null : PersonOf(account);
                    if (who != null)
                    {
                        try { _rankBook.Set(account, await _rankSites.ReadAsync(who, pressUpdate) ?? new AccountRanks(), DateTime.UtcNow); }
                        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is FormatException || ex is SiteRefusedException)
                        {
                            failed++; // what was known before stays on the card
                        }
                    }
                    _ranksDone++;
                    if (Window.IsDisposed) return;
                    Push();
                    if (_ranksDone < todo.Count) await Task.Delay(RankGapMs);
                }
                _rankBook.KeepOnly(_store.Accounts.Select(a => a.Id));
                _rankBook.Save();
            }
            finally
            {
                _ranksRunning = false;
                if (!Window.IsDisposed) Push();
            }
            if (failed > 0) _log.Write($"Ranks: {failed} of {todo.Count} could not be loaded");
            if (!pressUpdate) return;
            Status(failed == 0 ? "Ranks are up to date."
                : failed == todo.Count ? "Could not reach the stats sites. Showing the last known ranks."
                : $"Could not load {failed} of {todo.Count} ranks. Those show the last known numbers.");
        }
    }
}
