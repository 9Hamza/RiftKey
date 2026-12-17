using System;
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
        private LiveTracker _live;

        private void BuildLive()
        {
            _stats = new OpGg();
#if SANDBOX
            ILeagueClient league = new PretendLeague();
#else
            ILeagueClient league = new LeagueClient();
#endif
            _live = new LiveTracker(league, _stats, _log, Window.Post);
            _liveTimer.Tick += async (_, __) => await FollowLeague();
        }

        private async Task FollowLeague()
        {
            if (_flow.IsBusy || !_store.Welcomed || Window.WindowState == FormWindowState.Minimized) return;
            try { await _live.PollAsync(); }
            catch (Exception ex) { _log.Error("Could not follow League", ex); }
        }
    }
}
