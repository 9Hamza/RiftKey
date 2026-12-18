using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace RiftKey.Tests
{
    public class SignInFlowTests : IDisposable
    {
        /// <summary>Time only moves when the flow waits, so ten minute timeouts test in no time.</summary>
        private sealed class FakeClock : IClock
        {
            public DateTime UtcNow { get; private set; } = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
            public Action<DateTime> OnTick = _ => { };
            public Task Delay(int ms)
            {
                UtcNow = UtcNow.AddMilliseconds(ms);
                OnTick(UtcNow);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeUi : IFlowUi
        {
            public bool CapsLock { get; set; }
            public bool Answer = true, Closed;
            public readonly List<string> Asked = new List<string>(), Details = new List<string>(), Titles = new List<string>();
            public string Last;
            public void Busy(string title, string detail, bool canCancel) { Titles.Add(title); Details.Add(detail); }
            public void Idle(string message) => Last = message;
            public Task<bool> Confirm(string title, string message, string ok, bool danger, string cancel = "Cancel")
            {
                Asked.Add(title);
                return Task.FromResult(Answer);
            }
            public Task Notice(string title, string message) { Asked.Add(title); return Task.CompletedTask; }
            public Task<bool> EnsureRiotClient() => Task.FromResult(true);
            public void CloseApp() => Closed = true;
        }

        private sealed class FakeRiot : IRiotClient
        {
            public bool Game, InFront = true, TypingWorks = true, FieldsShow = true, WindowOpens = true, Readable = true, League;
            public bool SignsInAfterTyping = true, FailClose;
            public SignedIn Who, AfterLaunch, AfterTyping = new SignedIn { Id = "p1", RiotId = "One#EUW", Server = "EUW" };
            public readonly List<string> Calls = new List<string>();
            public string Typed;

            public bool IsGameRunning() => Game;
            public bool IsLeagueRunning() => League;
            public Task CloseEverythingAsync()
            {
                if (FailClose) throw new InvalidOperationException("Access denied.");
                Calls.Add("close");
                Who = null;
                return Task.CompletedTask;
            }
            public void ClearSession() => Calls.Add("clear");
            public void Launch(string path) { Calls.Add("launch"); Who = AfterLaunch; }
            public Task<LoginScreen> ReadLoginAsync()
            {
                var screen = new LoginScreen { Window = WindowOpens ? new IntPtr(1) : IntPtr.Zero, Seen = Readable && WindowOpens };
                if (FieldsShow && WindowOpens && Readable) screen.UserField = screen.PasswordField = new object();
                return Task.FromResult(screen);
            }
            public Task<SignedIn> GetSignedInAsync(int timeoutMs = 4000) => Task.FromResult(Who);
            public Task PressPlayAsync() { Calls.Add("play"); League = true; return Task.CompletedTask; }
            public bool IsInFront() => InFront;
            public void BringToFront(LoginScreen screen) { }
            public Task<bool> TypeSignInAsync(LoginScreen screen, string username, char[] password)
            {
                Calls.Add("type");
                Typed = username + "/" + new string(password);
                Password = password;
                if (TypingWorks && SignsInAfterTyping) Who = AfterTyping;
                return Task.FromResult(TypingWorks);
            }
            public char[] Password;
        }

        private readonly TempHome _home = new TempHome();
        private readonly FakeRiot _riot = new FakeRiot();
        private readonly FakeUi _ui = new FakeUi();
        private readonly FakeClock _clock = new FakeClock();
        private readonly Store _store;
        private readonly Account _account;
        private readonly SignInFlow _flow;

        public SignInFlowTests()
        {
            _store = _home.Open();
            _account = new Account { Id = "a1", Label = "Main", Username = "one", Password = Vault.Protect("secret"), Server = "NA" };
            _store.Accounts.Add(_account);
            _flow = new SignInFlow(_riot, _ui, _clock, _store, _home.Log);
        }

        public void Dispose() => _home.Dispose();

        private Task SignIn() => _flow.SignInAsync("a1");

        [Fact]
        public async Task Signs_in_remembers_what_riot_said_and_closes()
        {
            _store.CloseAfterSignIn = true;
            await SignIn();
            Assert.Equal(new[] { "close", "clear", "launch", "type", "play" }, _riot.Calls);
            Assert.Equal("one/secret", _riot.Typed);
            Assert.Equal("Signed in as Main. Riot says this account is on EUW, so I updated its server. League is opening.", _ui.Last);
            var saved = _home.Open();
            Assert.Equal("a1", saved.Active);
            Assert.Equal("p1", saved.Accounts[0].Puuid);
            Assert.Equal("EUW", saved.Accounts[0].Server);
            Assert.True(_ui.Closed);
            Assert.False(_flow.IsBusy);
        }

        [Fact]
        public async Task Stays_open_after_signing_in_unless_asked_to_step_aside()
        {
            await SignIn();
            Assert.False(_store.CloseAfterSignIn);
            Assert.False(_ui.Closed);
        }

        [Fact]
        public async Task Password_is_wiped_after_typing()
        {
            await SignIn();
            Assert.All(_riot.Password, c => Assert.Equal('\0', c));
        }

        [Fact]
        public async Task Declining_to_close_a_game_touches_nothing()
        {
            _riot.Game = true;
            _ui.Answer = false;
            await SignIn();
            Assert.Equal("A game is running", _ui.Asked.Single());
            Assert.Empty(_riot.Calls);
        }

        [Fact]
        public async Task Caps_lock_stops_before_closing_anything()
        {
            _ui.CapsLock = true;
            await SignIn();
            Assert.Equal("Caps Lock is on", _ui.Asked.Single());
            Assert.Empty(_riot.Calls);
        }

        [Fact]
        public async Task Unreadable_password_stops_before_closing_anything()
        {
            _account.Password = "AAAA";
            await SignIn();
            Assert.Equal("Password unreadable", _ui.Asked.Single());
            Assert.Empty(_riot.Calls);
        }

        [Fact]
        public async Task Waits_through_a_riot_update()
        {
            _riot.FieldsShow = false;
            var start = _clock.UtcNow;
            _clock.OnTick = now => _riot.FieldsShow = (now - start).TotalMinutes > 5;
            await SignIn();
            Assert.Contains(_ui.Details, d => d.StartsWith("The Riot Client is updating"));
            Assert.StartsWith("Signed in as Main.", _ui.Last);
        }

        [Fact]
        public async Task Cancel_while_waiting_types_nothing()
        {
            _riot.FieldsShow = false;
            _clock.OnTick = _ => _flow.Cancel();
            await SignIn();
            Assert.Equal("Canceled. The Riot Client is still open.", _ui.Last);
            Assert.DoesNotContain("type", _riot.Calls);
        }

        [Fact]
        public async Task Cancel_before_the_window_opens()
        {
            _riot.WindowOpens = false;
            _clock.OnTick = _ => _flow.Cancel();
            await SignIn();
            Assert.Equal("Canceled.", _ui.Last);
        }

        [Fact]
        public async Task Gives_up_when_nothing_opens()
        {
            _riot.WindowOpens = false;
            await SignIn();
            Assert.StartsWith("The Riot Client did not open.", _ui.Last);
        }

        [Fact]
        public async Task Unreadable_login_page_falls_back_to_the_focused_field()
        {
            _riot.Readable = false;
            await SignIn();
            Assert.Contains("type", _riot.Calls);
        }

        [Fact]
        public async Task Never_types_when_the_riot_client_is_not_in_front()
        {
            _riot.InFront = false;
            await SignIn();
            Assert.Contains("Click the Riot Client", _ui.Titles);
            Assert.DoesNotContain("type", _riot.Calls);
            Assert.StartsWith("I stopped typing", _ui.Last);
        }

        [Fact]
        public async Task Reports_typing_that_was_interrupted()
        {
            _riot.TypingWorks = false;
            await SignIn();
            Assert.StartsWith("I stopped typing", _ui.Last);
            Assert.Null(_store.Active);
        }

        [Fact]
        public async Task Another_account_signing_in_by_itself_is_not_claimed()
        {
            _account.Puuid = "p1";
            _riot.AfterLaunch = new SignedIn { Id = "someone else" };
            await SignIn();
            Assert.StartsWith("The Riot Client signed in to a different account", _ui.Last);
            Assert.DoesNotContain("type", _riot.Calls);
        }

        [Fact]
        public async Task Someone_else_signing_in_by_hand_is_not_saved_under_this_account()
        {
            _account.Puuid = "p1";
            _account.RiotId = "One#EUW";
            _riot.AfterTyping = new SignedIn { Id = "p2", RiotId = "Two#NA1", Server = "NA" };
            await SignIn();
            Assert.StartsWith("The Riot Client is signed in to a different account", _ui.Last);
            Assert.Equal("p1", _account.Puuid);
            Assert.Equal("One#EUW", _account.RiotId);
            Assert.Null(_store.Active);
        }

        [Fact]
        public async Task A_new_account_does_not_take_the_identity_of_a_saved_one()
        {
            _store.Accounts.Add(new Account { Id = "a2", Username = "two", Puuid = "p1" });
            await SignIn();
            Assert.StartsWith("The Riot Client is signed in to a different account", _ui.Last);
            Assert.Equal("", _account.Puuid);
        }

        [Fact]
        public async Task A_locked_accounts_file_does_not_stop_a_sign_in()
        {
            _store.Save();
            using (System.IO.File.Open(_home.Paths.DataFile, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
                await SignIn();
            Assert.StartsWith("Signed in as Main.", _ui.Last);
            Assert.Equal("a1", _store.Active);
        }

        [Fact]
        public async Task Wrong_password_asks_to_finish_there_then_gives_up()
        {
            _riot.SignsInAfterTyping = false;
            await SignIn();
            Assert.Contains("Almost there", _ui.Titles);
            Assert.StartsWith("I could not confirm", _ui.Last);
            Assert.Null(_store.Active);
        }

        [Fact]
        public async Task Restart_keeps_the_session_and_skips_typing_when_riot_remembers()
        {
            _account.Puuid = "p1";
            _store.Active = "a1";
            _riot.AfterLaunch = new SignedIn { Id = "p1", RiotId = "One#EUW", Server = "EUW" };
            await _flow.RestartAsync();
            Assert.Equal(new[] { "close", "launch", "play" }, _riot.Calls);
            Assert.Equal("a1", _store.Active);
        }

        [Fact]
        public async Task Restart_types_the_sign_in_when_riot_forgot()
        {
            _store.Active = "a1";
            await _flow.RestartAsync();
            Assert.Equal(new[] { "close", "launch", "type", "play" }, _riot.Calls);
        }

        [Fact]
        public async Task Restart_without_a_known_account_only_reopens()
        {
            await _flow.RestartAsync();
            Assert.Equal(new[] { "close", "launch" }, _riot.Calls);
        }

        [Fact]
        public async Task Sign_out_closes_and_forgets()
        {
            _store.Active = "a1";
            await _flow.SignOutAsync();
            Assert.Equal(new[] { "close", "clear" }, _riot.Calls);
            Assert.Null(_home.Open().Active);
        }

        [Fact]
        public async Task An_error_is_shown_and_the_next_try_works()
        {
            _riot.FailClose = true;
            await SignIn();
            Assert.StartsWith("Something went wrong: Access denied.", _ui.Last);
            _riot.FailClose = false;
            await SignIn();
            Assert.StartsWith("Signed in as Main.", _ui.Last);
        }

        [Fact]
        public async Task The_log_says_why_a_sign_in_ended()
        {
            _riot.SignsInAfterTyping = false;
            await SignIn();
            var log = System.IO.File.ReadAllText(_home.Paths.LogFile);
            Assert.Contains("Typed the sign in", log);
            Assert.Contains("Not accepted yet", log);
            Assert.Contains("Ended: I could not confirm the sign in for Main", log);
            Assert.DoesNotContain("secret", log);
        }

        [Fact]
        public async Task The_password_never_reaches_the_log()
        {
            await SignIn();
            Assert.DoesNotContain("secret", System.IO.File.ReadAllText(_home.Paths.LogFile));
        }
    }
}
