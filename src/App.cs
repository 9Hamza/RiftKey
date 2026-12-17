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

        public MainForm Window { get; }

        public App(AppPaths paths, Log log, string self)
        {
            _paths = paths;
            _log = log;
            _self = self;
            _store = new Store(paths, log, Program.Version);
#if SANDBOX
            _riot = new PretendRiotClient();
            _shortcuts = new Shortcuts(paths, _store, log, paths.Local, paths.Home);
#else
            _riot = new RiotClient(log);
            _shortcuts = new Shortcuts(paths, _store, log,
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs));
#endif
            if (!File.Exists(_store.RiotClientPath)) _store.RiotClientPath = RiotClient.FindExe() ?? _store.RiotClientPath;
            _flow = new SignInFlow(_riot, this, new SystemClock(), _store, log);
            _commands = BuildCommands();

            Window = new MainForm(paths) { Icon = FindIcon() };
            Window.MessageReceived += async message => await Handle(message);
            Window.Load += async (_, __) => await Start();
            _syncTimer.Tick += async (_, __) => await Sync();
            BuildLive();
        }

        public void Dispose()
        {
            _syncTimer.Dispose();
            _liveTimer.Dispose();
            _stats.Dispose();
            Window.Dispose();
        }

        private Icon FindIcon()
        {
            var file = _shortcuts.LeagueIconFile() ?? _self;
            try { return Icon.ExtractAssociatedIcon(file); }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException) { return null; }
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
                Window.Close();
            }
            catch (Exception ex)
            {
                _log.Error("Could not open the window", ex);
                MessageBox.Show($"RiftKey could not open: {ex.Message}", "RiftKey");
                Window.Close();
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
            ["home"] = _paths.Home,
            ["riotFolder"] = File.Exists(_store.RiotClientPath) ? Path.GetDirectoryName(_store.RiotClientPath) : null,
            ["desktop"] = Shortcuts.Exists(_shortcuts.Desktop),
            ["desktopStale"] = _shortcuts.IsStale(_shortcuts.Desktop),
            ["startMenu"] = Shortcuts.Exists(_shortcuts.StartMenu),
            ["busy"] = _busy,
            ["folders"] = _store.Folders.Select(f => new { id = f.Id, name = f.Name }).ToList(),
            // Never the password, encrypted or not
            ["accounts"] = _store.Accounts.Select(a => new
            {
                id = a.Id, label = a.Label, username = a.Username, riotId = a.RiotId,
                server = a.Server, folder = a.Folder, lastUsed = a.LastUsed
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
            if (_syncing || _flow.IsBusy || !_store.Welcomed || Window.WindowState == FormWindowState.Minimized) return;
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
        }

        void IFlowUi.CloseApp() => Window.Close();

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
                if (await Confirm("Update your shortcut?", "Your desktop shortcut still opens the old RiftKey script. Point it to the new app?", "Update", false, "Leave it"))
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
