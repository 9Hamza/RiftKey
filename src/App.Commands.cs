using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RiftKey
{
    /// <summary>Everything the page may ask for. Anything not listed here is ignored.</summary>
    internal sealed partial class App
    {
        private const int TextMax = 256;

        // The only requests that make sense while a sign in is running
        private static readonly HashSet<string> AllowedWhileBusy = new HashSet<string> { "ready", "painted", "cancel", "answer", "liveOpen", "windowMove", "windowSize", "windowMax", "backdrop" };
        // refreshRanks is not among them: nothing else should talk to the internet while a sign in types

        private readonly Dictionary<string, Func<Dictionary<string, object>, Task>> _commands;

        private Dictionary<string, Func<Dictionary<string, object>, Task>> BuildCommands()
        {
            var map = new Dictionary<string, Func<Dictionary<string, object>, Task>>
            {
                ["painted"] = async _ => await Opened(),
                ["signIn"] = m => _flow.SignInAsync(m.Text("id")),
                ["signOut"] = _ => _flow.SignOutAsync(),
                ["restart"] = _ => _flow.RestartAsync(),
                ["moveHome"] = _ => MoveHome(),
                ["liveOpen"] = m => _live.SetOpenAsync(m.Flag("on")),
                ["refreshRanks"] = _ => RefreshRanks()
            };
            void Add(string name, Action<Dictionary<string, object>> run) =>
                map[name] = m => { run(m); return Task.CompletedTask; };

            Add("ready", _ => Push());
            Add("windowMove", _ => Window.StartMoveOrSize(0));
            Add("windowSize", m => Window.StartMoveOrSize(m.Text("edge") == "left" ? Native.HitTopLeft : Native.HitTop));
            Add("windowMax", _ => Window.ToggleMaximize());
            Add("backdrop", m => Window.SetBackdrop(m.Flag("dim") ? System.Drawing.Color.FromArgb(3, 3, 3) : System.Drawing.Color.FromArgb(10, 10, 10)));
            Add("cancel", _ => _flow.Cancel());
            Add("answer", Answer);
            Add("liveRole", m => _live.ChooseRole(m.Text("role")));
            Add("liveOpponent", m => _live.ChooseOpponent(m.Whole("champion")));
            Add("liveMode", m => _live.ChooseMode(m.Text("mode")));
            Add("getPassword", SendPassword);
            Add("saveAccount", SaveAccount);
            Add("removeAccount", RemoveAccount);
            Add("placeAccount", PlaceAccount);
            Add("copyRiotId", CopyRiotId);
            Add("addFolder", AddFolder);
            Add("renameFolder", m => { FolderIn(m).Name = Store.CleanName(m.Text("name")); SaveAndPush(); });
            Add("deleteFolder", DeleteFolder);
            Add("setFilter", m => { _store.Filter = m.Text("filter"); _store.Save(); });
            Add("setSetting", SetSetting);
            Add("setShortcut", SetShortcut);
            Add("pickRiot", _ => PickRiotClient());
            Add("openHome", _ => Process.Start("explorer.exe", $"\"{_paths.Home}\"")?.Dispose());
            Add("reset", _ => Reset());
            Add("finishWelcome", FinishWelcome);
            return map;
        }

        private async Task Handle(Dictionary<string, object> message)
        {
            var type = message.Text("type");
            if (!_commands.TryGetValue(type, out var run) || (_flow.IsBusy && !AllowedWhileBusy.Contains(type))) return;
            try { await run(message); }
            catch (Exception ex)
            {
                _log.Error($"Could not do {type}", ex);
                Push();
                Status($"Something went wrong: {ex.Message}");
            }
        }

        private async Task Opened()
        {
            Window.Reveal();
            _log.Write("RiftKey opened");
            _syncTimer.Start();
            _liveTimer.Start();
            await Sync();
            var filling = FillInRanks();
            await Task.Delay(ShortcutQuestionMs);
            if (_store.Welcomed && !_flow.IsBusy) await AskAboutDesktop();
        }

        private void Answer(Dictionary<string, object> m)
        {
            var id = m.Text("id");
            if (!_questions.TryGetValue(id, out var question)) return;
            _questions.Remove(id);
            question.SetResult(m.Flag("ok"));
        }

        private Account AccountIn(Dictionary<string, object> m) =>
            _store.FindAccount(m.Text("id")) ?? throw new InvalidOperationException("That account is no longer saved.");

        private Folder FolderIn(Dictionary<string, object> m) =>
            _store.FindFolder(m.Text("id")) ?? throw new InvalidOperationException("That folder no longer exists.");

        /// <summary>Only when the Edit page opens, to fill its password field.</summary>
        private void SendPassword(Dictionary<string, object> m)
        {
            var account = AccountIn(m);
            var ok = Vault.TryUnprotect(account.Password, out var plain);
            Window.Post(new { type = "password", id = account.Id, password = ok ? new string(plain) : "" });
            if (ok) Array.Clear(plain, 0, plain.Length);
        }

        private void SaveAccount(Dictionary<string, object> m)
        {
            string Field(string key)
            {
                var text = m.Text(key).Trim();
                return text.Length <= TextMax ? text : throw new ArgumentException("That is too long.");
            }
            var username = Field("username");
            var password = m.Text("password");
            if (username.Length == 0) throw new ArgumentException("Enter the Riot username.");
            if (password.Length == 0 || password.Length > TextMax) throw new ArgumentException("Enter the password.");
            var server = Field("server");
            if (!Servers.Codes.Contains(server)) server = Servers.Default;

            var isNew = m.Text("id").Length == 0;
            var account = isNew ? new Account() : AccountIn(m);
            if (!isNew && !string.Equals(account.Username, username, StringComparison.OrdinalIgnoreCase))
            {
                // A different login is a different Riot account, so what Riot said before no longer holds
                account.RiotId = account.Puuid = "";
                if (_store.Active == account.Id) _store.Active = null;
            }
            account.Label = Field("label");
            account.Username = username;
            account.Password = Vault.Protect(password);
            account.Server = server;
            if (isNew || account.Folder != Field("folder")) _store.Place(account, Field("folder"));
            SaveAndPush();
            Status(isNew ? "Account saved. Add another, or press Sign in on one to play." : "Account updated.");
        }

        private void RemoveAccount(Dictionary<string, object> m)
        {
            var account = AccountIn(m);
            _store.RemoveAccount(account);
            SaveAndPush();
            Status($"Removed {account.DisplayName}.");
        }

        private void PlaceAccount(Dictionary<string, object> m)
        {
            var account = AccountIn(m);
            var from = _store.FolderName(account.Folder);
            var reorder = m.Flag("reorder");
            _store.Place(account, m.Text("folder"), m.Text("before"));
            SaveAndPush();
            if (reorder) return;
            Status(account.Folder.Length > 0
                ? $"Moved {account.DisplayName} to {_store.FolderName(account.Folder)}."
                : $"Took {account.DisplayName} out of {from}.");
        }

        private void CopyRiotId(Dictionary<string, object> m)
        {
            var id = AccountIn(m).RiotId;
            if (id.Length == 0) return;
            Clipboard.SetText(id);
            Status($"Copied {id}.");
        }

        private void AddFolder(Dictionary<string, object> m)
        {
            if (!Guid.TryParse(m.Text("id"), out var id)) throw new ArgumentException("The folder id is not valid.");
            var folder = _store.AddFolder(id.ToString(), m.Text("name"));
            var account = _store.FindAccount(m.Text("account"));
            if (account != null) _store.Place(account, folder.Id);
            SaveAndPush();
            if (m.Flag("quiet")) return;
            Status(account != null
                ? $"Created {folder.Name} and moved {account.DisplayName} into it."
                : $"Created {folder.Name}. Drag accounts onto it to fill it.");
        }

        private void DeleteFolder(Dictionary<string, object> m)
        {
            var folder = FolderIn(m);
            _store.DeleteFolder(folder);
            SaveAndPush();
            Status($"Deleted {folder.Name}. Its accounts are under No folder.");
        }

        private void SetSetting(Dictionary<string, object> m)
        {
            var on = m.Flag("on");
            switch (m.Text("key"))
            {
                case "autoPlay": _store.AutoPlay = on; break;
                case "closeAfterSignIn": _store.CloseAfterSignIn = on; break;
                case "startWithWindows": _autoStart.Set(on); Push(); return;
                default: return;
            }
            SaveAndPush();
        }

        private void SetShortcut(Dictionary<string, object> m)
        {
            var desktop = m.Text("which") == "desktop";
            _shortcuts.Set(desktop ? _shortcuts.Desktop : _shortcuts.StartMenu, m.Flag("on"));
            if (desktop) _store.DesktopAsked = true;
            SaveAndPush();
        }

        private async Task MoveHome()
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = "Choose where RiftKey keeps the app, your saved accounts and its log.",
                SelectedPath = _paths.Home
            })
            {
                if (dialog.ShowDialog(Window) != DialogResult.OK) return;
                try { Installer.MoveHome(_paths, _log, _self, dialog.SelectedPath); }
                catch (Exception ex)
                {
                    _log.Error("Move failed", ex);
                    await Notice("Could not move", $"The files stayed in {_paths.Home}. {ex.Message}");
                    return;
                }
            }
            _shortcuts.RefreshStartMenu();
            Push();
            await AskAboutDesktop();
        }

        private void Reset()
        {
            _store.Reset();
            _rankBook.Clear();
            _siteCache.Clear();
            _store.RiotClientPath = RiotClient.FindExe();
            _log.Write("Reset everything");
            Push();
        }

        private void FinishWelcome(Dictionary<string, object> m)
        {
            _store.Welcomed = _store.DesktopAsked = true;
            SaveAndPush();
            if (!m.Flag("desktop")) return;
            try { CreateDesktop("Shortcut added to your desktop."); }
            catch (Exception ex)
            {
                _log.Error("Desktop shortcut", ex);
                Status("Could not create the desktop shortcut. You can try again in Settings.");
            }
        }
    }
}
