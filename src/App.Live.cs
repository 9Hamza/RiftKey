using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RiftKey
{
    /// <summary>The Live page: champion select and the running game.</summary>
    internal sealed partial class App
    {
        private const int LiveMs = 2500;

        private readonly Timer _liveTimer = new Timer { Interval = LiveMs };
        private OpGg _stats;
        private Web _web;
        private SiteCache _siteCache;
        private LiveTracker _live;

        private void BuildLive()
        {
            _stats = new OpGg();
#if SANDBOX
            ILeagueClient league = new PretendLeague();
#else
            ILeagueClient league = new LeagueClient();
#endif
            _web = new Web();
            _siteCache = new SiteCache(_paths.SiteCache);
            _siteCache.DropOld();
            _live = new LiveTracker(league, new Combined(_stats, _web, _siteCache, _log), _log, Window.Post, TierOf);
            _liveTimer.Tick += async (_, __) => await FollowLeague();
        }

        /// <summary>The Solo rank on the card of the account League is signed in to. Null when RiftKey has no such card or rank.</summary>
        private string TierOf(Person me)
        {
            if (me == null || !me.IsKnown) return null;
            var account = _store.Accounts.FirstOrDefault(a => PersonOf(a)?.Key == me.Key);
            var tier = account == null ? null : _rankBook.For(account)?.Solo.Tier;
            return string.IsNullOrEmpty(tier) ? null : tier;
        }

        private async Task FollowLeague()
        {
            if (_flow.IsBusy || !_store.Welcomed || !Window.Visible || Window.WindowState == FormWindowState.Minimized) return;
            try { await _live.PollAsync(); }
            catch (Exception ex) { _log.Error("Could not follow League", ex); }
        }
    }
}
