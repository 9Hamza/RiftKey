using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RiftKey
{
    internal interface IClock
    {
        DateTime UtcNow { get; }
        Task Delay(int ms);
    }

    internal sealed class SystemClock : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public Task Delay(int ms) => Task.Delay(ms);
    }

    /// <summary>What the flow needs from the window.</summary>
    internal interface IFlowUi
    {
        bool CapsLock { get; }
        void Busy(string title, string detail, bool canCancel);
        void Idle(string message);
        Task<bool> Confirm(string title, string message, string ok, bool danger, string cancel = "Cancel");
        Task Notice(string title, string message);
        /// <summary>Finds the Riot Client or asks for it. False if there is still none.</summary>
        Task<bool> EnsureRiotClient();
        void CloseApp();
    }

    /// <summary>Signing in, signing out and restarting. Runs on the UI thread and only ever awaits.</summary>
    internal sealed class SignInFlow
    {
        private enum Wait { Ok, Canceled, TimedOut }

        private const int OpenSeconds = 600, LoginSeconds = 900, UpdateNoticeSeconds = 12, UnreadableSeconds = 20;
        private const int FrontSeconds = 30, CheckSeconds = 25, FinishSeconds = 240, RiotIdTries = 6, LeagueSeconds = 15;
        private const int CloseAppDelayMs = 1600;
        private const string StillOpen = "Canceled. The Riot Client is still open.";

        private readonly IRiotClient _riot;
        private readonly IFlowUi _ui;
        private readonly IClock _clock;
        private readonly Store _store;
        private readonly Log _log;
        private bool _cancel;

        public bool IsBusy { get; private set; }

        public SignInFlow(IRiotClient riot, IFlowUi ui, IClock clock, Store store, Log log)
        {
            _riot = riot;
            _ui = ui;
            _clock = clock;
            _store = store;
            _log = log;
        }

        public void Cancel() => _cancel = true;

        public Task SignInAsync(string id) => Guard(() => SignIn(_store.FindAccount(id), false));

        /// <summary>For a frozen client: closes everything and gets the same account back in.</summary>
        public Task RestartAsync() => Guard(() =>
        {
            var account = _store.FindAccount(_store.Active);
            return account != null ? SignIn(account, true) : RestartOnly();
        });

        public Task SignOutAsync() => Guard(async () =>
        {
            if (!await ConfirmNotInGame()) return;
            _ui.Busy("Signing out", "Closing League and the Riot Client.", false);
            await CloseRiot(true);
            Done("Signed out. League and the Riot Client are closed.");
        });

        private async Task Guard(Func<Task> work)
        {
            if (IsBusy) return;
            IsBusy = true;
            _cancel = false;
            try { await work(); }
            catch (Exception ex)
            {
                _log.Error("Error", ex);
                Done($"Something went wrong: {ex.Message} The log is in Settings, Open app folder.");
            }
            finally { IsBusy = false; }
        }

        /// <summary>Ends the work and writes down why, so the log explains a sign in that did not finish.</summary>
        private void Done(string message)
        {
            _log.Write($"Ended: {message}");
            _ui.Idle(message);
        }

        private async Task<bool> ConfirmNotInGame() =>
            !_riot.IsGameRunning() || await _ui.Confirm("A game is running",
                "Continuing will close it, and leaving a match can get you a penalty.", "Close it", true);

        private async Task CloseRiot(bool forget)
        {
            await _riot.CloseEverythingAsync();
            if (forget) _riot.ClearSession();
            _store.Active = null;
            Save();
        }

        /// <summary>A file held for a moment by a backup or antivirus must not stop a sign in half way. The next save catches up.</summary>
        private void Save()
        {
            try { _store.Save(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _log.Error("Could not save", ex); }
        }

        private async Task RestartOnly()
        {
            if (!await ConfirmNotInGame() || !await _ui.EnsureRiotClient()) return;
            _ui.Busy("Restarting the client", "Closing League and the Riot Client.", false);
            await CloseRiot(false);
            _riot.Launch(_store.RiotClientPath);
            Done("The Riot Client is opening again.");
        }

        private async Task SignIn(Account account, bool restart)
        {
            if (account == null || !await ConfirmNotInGame() || !await _ui.EnsureRiotClient()) return;
            if (_ui.CapsLock)
            {
                await _ui.Notice("Caps Lock is on", "Turn it off so your password is typed correctly, then press Sign in again.");
                return;
            }
            if (!Vault.TryUnprotect(account.Password, out var password))
            {
                await _ui.Notice("Password unreadable",
                    $"I could not read the saved password for {account.DisplayName}. Open its menu, choose Edit, and enter it again.");
                return;
            }
            try { await SignIn(account, password, restart); }
            finally { Array.Clear(password, 0, password.Length); }
        }

        private async Task SignIn(Account account, char[] password, bool restart)
        {
            var title = (restart ? "Restarting as " : "Signing in as ") + account.DisplayName;
            _ui.Busy(title, "Closing League and the Riot Client.", false);
            await CloseRiot(!restart);

            _ui.Busy(title, "Opening the Riot Client. If it is updating itself first, this can take a few minutes.", true);
            _riot.Launch(_store.RiotClientPath);
            var opened = await Until(async () => (await _riot.ReadLoginAsync()).IsOpen, OpenSeconds);
            if (opened == Wait.Canceled) { Done("Canceled."); return; }
            if (opened == Wait.TimedOut)
            {
                Done("The Riot Client did not open. Try again, or set its location in Settings.");
                return;
            }

            _ui.Busy(title, "Waiting for the login screen.", true);
            var (ready, screen, already) = await WaitForLogin(title);
            if (ready == Wait.Canceled) { Done(StillOpen); return; }
            if (ready == Wait.TimedOut) { Done("The login screen did not show. Try again in a moment."); return; }
            if (already != null)
            {
                if (already.Id == account.Puuid) await Finish(account, already);
                else Done("The Riot Client signed in to a different account by itself. Press Sign out, then try again.");
                return;
            }

            if (!await Type(title, screen, account.Username, password))
            {
                Done(_cancel ? StillOpen
                    : "I stopped typing because the Riot Client was not the active window. Press Sign in to try again.");
                return;
            }
            await ConfirmSignedIn(account, title);
        }

        /// <summary>Ends when the fields show, the client signs in by itself, or nothing can be read and focus must do.</summary>
        private async Task<(Wait, LoginScreen, SignedIn)> WaitForLogin(string title)
        {
            var started = _clock.UtcNow;
            var seen = false;
            var updating = false;
            while (Seconds(started) < LoginSeconds)
            {
                if (_cancel) return (Wait.Canceled, null, null);
                var who = await _riot.GetSignedInAsync();
                if (who?.Id != null) return (Wait.Ok, null, who);
                var screen = await _riot.ReadLoginAsync();
                if (_cancel) return (Wait.Canceled, null, null);
                if (screen.IsReady) return (Wait.Ok, screen, null);

                seen |= screen.Seen;
                if (seen && !updating && Seconds(started) > UpdateNoticeSeconds)
                {
                    updating = true;
                    _log.Write("Waiting for a Riot Client update before signing in");
                    _ui.Busy(title, "The Riot Client is updating or still loading. I will sign you in as soon as the login screen shows, so you can leave this open.", true);
                }
                if (!seen && screen.IsOpen && Seconds(started) > UnreadableSeconds)
                {
                    _log.Write("Login fields not readable, typing into the focused field");
                    await _clock.Delay(1500);
                    return (_cancel ? Wait.Canceled : Wait.Ok, screen, null);
                }
                await _clock.Delay(1000);
            }
            return (Wait.TimedOut, null, null);
        }

        private async Task<bool> Type(string title, LoginScreen screen, string username, char[] password)
        {
            const string typing = "Typing your sign in. Please do not touch the keyboard for a moment.";
            _log.Write(screen.IsReady ? "Login screen is ready" : "Login screen is open");
            _ui.Busy(title, typing, false);
            _riot.BringToFront(screen);
            await _clock.Delay(500);
            if (!_riot.IsInFront())
            {
                _ui.Busy("Click the Riot Client", "Windows would not let me bring it to the front. Click anywhere on the Riot Client and I will type your sign in.", true);
                if (await Until(() => Task.FromResult(_riot.IsInFront()), FrontSeconds, 250) != Wait.Ok) return false;
                _ui.Busy(title, typing, false);
                await _clock.Delay(300);
            }
            return await _riot.TypeSignInAsync(screen, username, password);
        }

        private async Task ConfirmSignedIn(Account account, string title)
        {
            _log.Write("Typed the sign in, waiting for Riot to accept it");
            _ui.Busy(title, "Checking that the sign in worked.", true);
            SignedIn who = null;
            async Task<bool> Check() => (who = await _riot.GetSignedInAsync()) != null;
            var result = await Until(Check, CheckSeconds);
            if (result == Wait.TimedOut)
            {
                _log.Write("Not accepted yet: wrong password, a code or a quick check");
                _ui.Busy("Almost there", "Finish signing in on the Riot Client. If it asks for a code or a quick check, complete it there. If the password was wrong, press Cancel and use Edit on this account.", true);
                result = await Until(Check, FinishSeconds);
            }
            if (result == Wait.Ok && IsSomeoneElse(account, who))
                Done($"The Riot Client is signed in to a different account, so I left {account.DisplayName} as it was.");
            else if (result == Wait.Ok) await Finish(account, who);
            else if (result == Wait.Canceled) Done(StillOpen);
            else Done($"I could not confirm the sign in for {account.DisplayName}. Check the Riot Client.");
        }

        /// <summary>Someone can sign in by hand while this waits, and that must not be saved under this account.</summary>
        private bool IsSomeoneElse(Account account, SignedIn who)
        {
            if (who.Id == null) return false;
            return account.Puuid.Length > 0
                ? account.Puuid != who.Id
                : _store.Accounts.Any(a => a != account && a.Puuid == who.Id);
        }

        private async Task Finish(Account account, SignedIn who)
        {
            for (var i = 0; i < RiotIdTries && who.RiotId == null; i++)
            {
                await _clock.Delay(1000);
                who = await _riot.GetSignedInAsync() ?? who;
            }
            var note = Remember(account, who);
            _log.Write($"Signed in: {account.DisplayName}");

            var league = " Press Play in the Riot Client. If League has an update, the Riot Client downloads it first.";
            if (_store.AutoPlay)
            {
                _ui.Busy($"Signed in as {account.DisplayName}", "Starting League.", false);
                await _riot.PressPlayAsync();
                if (await Until(() => Task.Run(() => _riot.IsLeagueRunning()), LeagueSeconds) == Wait.Ok) league = " League is opening.";
            }
            Done($"Signed in as {account.DisplayName}.{note}{league}");
            if (!_store.CloseAfterSignIn) return;
            await _clock.Delay(CloseAppDelayMs);
            _ui.CloseApp();
        }

        /// <summary>Saves what Riot said about the account. Returns a note if its server had to change.</summary>
        private string Remember(Account account, SignedIn who)
        {
            var note = "";
            if (who.Id != null) account.Puuid = who.Id;
            if (who.RiotId != null) account.RiotId = who.RiotId;
            if (who.Server != null && who.Server != account.Server)
            {
                if (account.Server.Length > 0) note = $" Riot says this account is on {who.Server}, so I updated its server.";
                account.Server = who.Server;
            }
            account.LastUsed = _clock.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            _store.Active = account.Id;
            Save();
            return note;
        }

        private double Seconds(DateTime since) => (_clock.UtcNow - since).TotalSeconds;

        private async Task<Wait> Until(Func<Task<bool>> test, int seconds, int everyMs = 1000)
        {
            var started = _clock.UtcNow;
            while (Seconds(started) < seconds)
            {
                if (_cancel) return Wait.Canceled;
                if (await test()) return _cancel ? Wait.Canceled : Wait.Ok;
                await _clock.Delay(everyMs);
            }
            return Wait.TimedOut;
        }
    }
}
