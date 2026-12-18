using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace RiftKey
{
    /// <summary>Connects the page to everything real: the saved data, the Riot Client and Windows.</summary>
    internal sealed partial class App : IFlowUi, IDisposable
    {
        private const int SyncMs = 3000, SyncTimeoutMs = 2000, ShortcutQuestionMs = 600;
        private const string RuntimePage = "https://developer.microsoft.com/microsoft-edge/webview2/";

        private readonly AppPaths _paths;
        private readonly Log _log;
        private readonly string _self;
        private readonly Store _store;
        private readonly Shortcuts _shortcuts;
        private readonly IRiotClient _riot;
        private readonly SignInFlow _flow;
        private readonly Timer _syncTimer = new Timer { Interval = SyncMs };
        private readonly Dictionary<string, TaskCompletionSource<bool>> _questions = new Dictionary<string, TaskCompletionSource<bool>>();
        private Dictionary<string, object> _busy;
        private bool _syncing;
        private readonly Prefs _prefs;
        private readonly IAutoStart _autoStart;
        private readonly Tray _tray;
        private readonly System.Threading.EventWaitHandle _showSignal;
        private System.Threading.RegisteredWaitHandle _showWait;

        public MainForm Window { get; }

        public App(AppPaths paths, Log log, string self, System.Threading.EventWaitHandle showSignal)
        {
            _showSignal = showSignal;
            _prefs = new Prefs(paths);
            _paths = paths;
            _log = log;
            _self = self;
            _store = new Store(paths, log, Program.Version);
#if SANDBOX
            _riot = new PretendRiotClient();
            _shortcuts = new Shortcuts(paths, _store, log, paths.Local, paths.Home);
            _autoStart = new PretendAutoStart(paths);
#else
            _riot = new RiotClient(log);
            _shortcuts = new Shortcuts(paths, _store, log,
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs));
            var run = new RegistryAutoStart(paths);
            try { run.Refresh(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException) { log.Error("Start with Windows", ex); }
            _autoStart = run;
#endif
            if (!File.Exists(_store.RiotClientPath)) _store.RiotClientPath = RiotClient.FindExe() ?? _store.RiotClientPath;
            _flow = new SignInFlow(_riot, this, new SystemClock(), _store, log);
            _commands = BuildCommands();

            MoveToTrayMeaning();
            Window = new MainForm(paths);
            Window.MessageReceived += async message => await Handle(message);
            Window.HiddenToTray += HintAboutTray;
            _tray = new Tray(AppIcon.Small());
            _tray.OpenAsked += Window.ShowFromTray;
            _tray.QuitAsked += Window.Quit;
            _syncTimer.Tick += async (_, __) => await Sync();
            BuildLive();
            BuildRanks();
        }

        /// <summary>Runs until Quit. Hidden means the window stays in the tray until it is asked for.</summary>
        public void Run(bool hidden)
        {
            var context = new ApplicationContext();
            Window.FormClosed += (_, __) => context.ExitThread();
            var handle = Window.Handle; // exists before the window shows, so a tray start can load the page too
            _showWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(_showSignal,
                (_, __) => { try { Window.BeginInvoke((Action)Window.ShowFromTray); } catch (InvalidOperationException) { } }, null, -1, false);
            if (!hidden) Window.Show();
            Window.BeginInvoke((Action)(async () => await Start()));
            Application.Run(context);
        }

        /// <summary>
        /// "Close RiftKey when done" used to quit and was on by default. It now hides to the tray and is off
        /// by default, so the old default is cleared once.
        /// </summary>
        private void MoveToTrayMeaning()
        {
            const string key = "trayMeaning";
            if (_prefs.Has(key)) return;
            _prefs.Mark(key);
            if (!_store.CloseAfterSignIn) return;
            _store.CloseAfterSignIn = false;
            try { _store.Save(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _log.Error("Could not save", ex); }
        }

        private void HintAboutTray()
        {
            const string key = "trayHint";
            if (_prefs.Has(key)) return;
            _prefs.Mark(key);
            _tray.Say("RiftKey is still running", "It lives here next to the clock. Right click the icon and choose Quit to close it.");
        }

        public void Dispose()
        {
            _showWait?.Unregister(null);
            _tray.Dispose();
            _syncTimer.Dispose();
            _liveTimer.Dispose();
            _rankSites.Dispose();
            _stats.Dispose();
            _web.Dispose();
            Window.Dispose();
        }

        private async Task Start()
        {
            try
            {
                _shortcuts.RefreshStartMenu();
                await Window.StartAsync();
            }
            catch (WebView2RuntimeNotFoundException)
            {
                _log.Write("WebView2 runtime is missing");
                if (MessageBox.Show("RiftKey needs Microsoft's free WebView2 Runtime, which is missing on this PC. Open its download page?",
                        "RiftKey", MessageBoxButtons.YesNo) == DialogResult.Yes) Process.Start(RuntimePage);
                Window.Quit();
            }
            catch (Exception ex)
            {
                _log.Error("Could not open the window", ex);
                MessageBox.Show($"RiftKey could not open: {ex.Message}", "RiftKey");
                Window.Quit();
            }
        }

        // ---- Keeping the page current ----

        private void Push() => Window.Post(new Dictionary<string, object>
        {
            ["type"] = "state",
            ["version"] = Program.Version,
            ["welcomed"] = _store.Welcomed,
            ["active"] = _store.Active,
            ["filter"] = _store.Filter,
            ["autoPlay"] = _store.AutoPlay,
            ["closeAfterSignIn"] = _store.CloseAfterSignIn,
            ["startWithWindows"] = _autoStart.IsOn,
            ["nativeDrag"] = Window.NativeDrag,
            ["home"] = _paths.Home,
            ["riotFolder"] = File.Exists(_store.RiotClientPath) ? Path.GetDirectoryName(_store.RiotClientPath) : null,
            ["desktop"] = Shortcuts.Exists(_shortcuts.Desktop),
            ["desktopStale"] = _shortcuts.IsStale(_shortcuts.Desktop),
            ["startMenu"] = Shortcuts.Exists(_shortcuts.StartMenu),
            ["busy"] = _busy,
            ["ranks"] = RankJob(),
            ["folders"] = _store.Folders.Select(f => new { id = f.Id, name = f.Name }).ToList(),
            // Never the password, encrypted or not
            ["accounts"] = _store.Accounts.Select(a => new
            {
                id = a.Id, label = a.Label, username = a.Username, riotId = a.RiotId,
                server = a.Server, folder = a.Folder, lastUsed = a.LastUsed, ranks = _rankBook.For(a)?.ForPage()
            }).ToList()
        });

        private void Status(string text) => Window.Post(new { type = "status", text });

        private void SaveAndPush()
        {
            _store.Save();
            Push();
        }

        /// <summary>Follows the Riot Client, so signing in or out there shows here too.</summary>
        private async Task Sync()
        {
            if (_syncing || _flow.IsBusy || !_store.Welcomed || !Window.Visible || Window.WindowState == FormWindowState.Minimized) return;
            _syncing = true;
            try
            {
                var who = await _riot.GetSignedInAsync(SyncTimeoutMs);
                if (_flow.IsBusy || Window.IsDisposed) return;
                var known = who?.Id == null ? null : _store.Accounts.FirstOrDefault(a => a.Puuid == who.Id)?.Id;
                var active = who != null && who.Id == null ? _store.Active : known;
                if (active == _store.Active) return;
                _store.Active = active;
                SaveAndPush();
            }
            catch (Exception ex) { _log.Error("Status check failed", ex); }
            finally { _syncing = false; }
        }

        // ---- What the sign in flow asks of the window ----

        bool IFlowUi.CapsLock => Control.IsKeyLocked(Keys.CapsLock);

        void IFlowUi.Busy(string title, string detail, bool canCancel)
        {
            _busy = new Dictionary<string, object> { ["title"] = title, ["detail"] = detail, ["cancel"] = canCancel };
            Push();
        }

        void IFlowUi.Idle(string message)
        {
            _busy = null;
            Push();
            Status(message);
            var filling = FillInRanks(); // a first sign in is when an account's Riot ID becomes known
        }

        void IFlowUi.CloseApp() => Window.HideToTray();

        public Task<bool> Confirm(string title, string message, string ok, bool danger, string cancel = "Cancel")
        {
            var id = Guid.NewGuid().ToString();
            var answer = new TaskCompletionSource<bool>();
            _questions[id] = answer;
            Window.Post(new { type = "ask", id, title, message, ok, danger, cancel });
            return answer.Task;
        }

        public Task Notice(string title, string message) => Confirm(title, message, "OK", false, null);

        public async Task<bool> EnsureRiotClient()
        {
            if (File.Exists(_store.RiotClientPath)) return true;
            _store.RiotClientPath = RiotClient.FindExe();
            if (_store.RiotClientPath != null) { _store.Save(); return true; }
            await Notice("Riot Client not found", @"Point me to RiotClientServices.exe. It is usually in C:\Riot Games\Riot Client.");
            return PickRiotClient();
        }

        private bool PickRiotClient()
        {
            using (var dialog = new OpenFileDialog { Title = "Find RiotClientServices.exe", Filter = "Riot Client|RiotClientServices.exe" })
            {
                if (Directory.Exists(@"C:\Riot Games")) dialog.InitialDirectory = @"C:\Riot Games";
                if (dialog.ShowDialog(Window) != DialogResult.OK) return false;
                _store.RiotClientPath = dialog.FileName;
                SaveAndPush();
                return true;
            }
        }

        // ---- The desktop shortcut is only ever touched after a yes ----

        private async Task AskAboutDesktop()
        {
            if (Shortcuts.Exists(_shortcuts.Desktop))
            {
                if (!_shortcuts.IsStale(_shortcuts.Desktop)) return;
                if (await Confirm("Update your shortcut?", "Your desktop shortcut is out of date. Point it to this RiftKey, with its own icon?", "Update", false, "Leave it"))
                    CreateDesktop("Desktop shortcut updated.");
                return;
            }
            if (_store.DesktopAsked) return;
            _store.DesktopAsked = true;
            _store.Save();
            if (await Confirm("Add a desktop shortcut?", "Put RiftKey on your desktop so it opens in one click? You can change this any time in Settings.", "Add to desktop", false, "Not now"))
                CreateDesktop("Shortcut added to your desktop.");
        }

        private void CreateDesktop(string done)
        {
            _shortcuts.Set(_shortcuts.Desktop, true);
            Push();
            Status(done);
        }
    }
}
