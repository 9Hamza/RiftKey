using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RiftKey
{
    /// <summary>One ranked queue. An empty tier means unranked.</summary>
    internal sealed class QueueRank
    {
        public static readonly string[] Tiers =
            { "iron", "bronze", "silver", "gold", "platinum", "emerald", "diamond", "master", "grandmaster", "challenger" };

        public string Tier = "";
        public int Division, Points, Wins, Losses;

        public bool IsRanked => Tier.Length > 0;

        /// <summary>Anything a site sends that is not a real tier counts as unranked.</summary>
        public static QueueRank From(string tier, int division, int points, int wins, int losses)
        {
            var known = (tier ?? "").Trim().ToLowerInvariant();
            if (!Tiers.Contains(known)) return new QueueRank();
            return new QueueRank
            {
                Tier = known, Division = Math.Max(0, Math.Min(4, division)), Points = Math.Max(0, points),
                Wins = Math.Max(0, wins), Losses = Math.Max(0, losses)
            };
        }

        /// <summary>Sites write a division as I to IV, or as 1 to 4.</summary>
        public static int DivisionFrom(string text)
        {
            switch ((text ?? "").Trim().ToUpperInvariant())
            {
                case "I": case "1": return 1;
                case "II": case "2": return 2;
                case "III": case "3": return 3;
                case "IV": case "4": return 4;
                default: return 0;
            }
        }

        public object ForPage() => IsRanked
            ? new { tier = Tier, division = Division, points = Points, wins = Wins, losses = Losses } : null;

        public Dictionary<string, object> ForFile() => new Dictionary<string, object>
            { ["tier"] = Tier, ["division"] = Division, ["points"] = Points, ["wins"] = Wins, ["losses"] = Losses };

        public static QueueRank FromFile(Dictionary<string, object> j) =>
            From(j.Text("tier"), j.Whole("division"), j.Whole("points"), j.Whole("wins"), j.Whole("losses"));
    }

    /// <summary>What the stats sites said about one account, and when.</summary>
    internal sealed class AccountRanks
    {
        public QueueRank Solo = new QueueRank(), Flex = new QueueRank();
        /// <summary>The site the numbers came from. Empty when no site knew the player.</summary>
        public string Source = "";
        public string RiotId = "", Server = "", UpdatedAt = "";

        public bool HasRank => Solo.IsRanked || Flex.IsRanked;

        public object ForPage() => new { solo = Solo.ForPage(), flex = Flex.ForPage(), updatedAt = UpdatedAt, source = Source };
    }

    /// <summary>
    /// The last known ranks, kept in their own file so accounts.json stays exactly as it was.
    /// An entry only counts for the Riot ID and server it was looked up with.
    /// </summary>
    internal sealed class RankBook
    {
        private readonly string _file;
        private readonly Log _log;
        private readonly Dictionary<string, AccountRanks> _byAccount = new Dictionary<string, AccountRanks>();

        public RankBook(string file, Log log)
        {
            _file = file;
            _log = log;
            Load();
        }

        public AccountRanks For(Account account) =>
            _byAccount.TryGetValue(account.Id, out var known) && known.RiotId == account.RiotId && known.Server == account.Server ? known : null;

        public void Set(Account account, AccountRanks ranks, DateTime now)
        {
            ranks.RiotId = account.RiotId;
            ranks.Server = account.Server;
            ranks.UpdatedAt = now.ToUniversalTime().ToString("o");
            _byAccount[account.Id] = ranks;
        }

        /// <summary>Drops what belongs to accounts that are gone.</summary>
        public void KeepOnly(IEnumerable<string> accountIds)
        {
            var keep = new HashSet<string>(accountIds);
            foreach (var id in _byAccount.Keys.Where(id => !keep.Contains(id)).ToList()) _byAccount.Remove(id);
        }

        public void Clear()
        {
            _byAccount.Clear();
            try { File.Delete(_file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _log.Error("Could not delete the saved ranks", ex); }
        }

        private void Load()
        {
            if (!File.Exists(_file)) return;
            try
            {
                var accounts = Json.ParseObject(File.ReadAllText(_file)).Map("accounts");
                if (accounts == null) return;
                foreach (var pair in accounts)
                {
                    if (!(pair.Value is Dictionary<string, object> j)) continue;
                    _byAccount[pair.Key] = new AccountRanks
                    {
                        RiotId = j.Text("riotId"), Server = j.Text("server"), UpdatedAt = j.Text("updatedAt"), Source = j.Text("source"),
                        Solo = QueueRank.FromFile(j.Map("solo")), Flex = QueueRank.FromFile(j.Map("flex"))
                    };
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)
            {
                // Only a cache: a damaged one is simply looked up again
                _log.Error("Could not read the saved ranks", ex);
            }
        }

        public void Save()
        {
            var accounts = _byAccount.ToDictionary(p => p.Key, p => (object)new Dictionary<string, object>
            {
                ["riotId"] = p.Value.RiotId, ["server"] = p.Value.Server, ["updatedAt"] = p.Value.UpdatedAt, ["source"] = p.Value.Source,
                ["solo"] = p.Value.Solo.ForFile(), ["flex"] = p.Value.Flex.ForFile()
            });
            try { File.WriteAllText(_file, Json.Pretty(new Dictionary<string, object> { ["accounts"] = accounts }), new UTF8Encoding(false)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _log.Error("Could not save the ranks", ex); }
        }
    }
}
