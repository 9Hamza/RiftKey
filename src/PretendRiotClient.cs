#if SANDBOX
using System;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>Sandbox builds only: acts like a Riot Client without touching the real one.</summary>
    internal sealed class PretendRiotClient : IRiotClient
    {
        private DateTime _launched = DateTime.MaxValue;
        private string _signedIn;
        private bool _league;

        private double Age => (DateTime.UtcNow - _launched).TotalSeconds;

        public bool IsGameRunning() => Environment.GetEnvironmentVariable("RIFTKEY_PRETEND_GAME") == "1";
        public bool IsLeagueRunning() => _league;

        public async Task CloseEverythingAsync()
        {
            await Task.Delay(1200);
            _launched = DateTime.MaxValue;
            _league = false;
        }

        public void ClearSession() => _signedIn = null;
        public void Launch(string riotClientPath) => _launched = DateTime.UtcNow;

        public Task<LoginScreen> ReadLoginAsync()
        {
            var screen = new LoginScreen { Window = Age > 1 ? new IntPtr(1) : IntPtr.Zero, Seen = Age > 1 };
            if (Age > 3) screen.UserField = screen.PasswordField = new object();
            return Task.FromResult(screen);
        }

        public Task<SignedIn> GetSignedInAsync(int timeoutMs = 4000) => Task.FromResult(_signedIn == null ? null
            : new SignedIn { Id = "pretend " + _signedIn, RiotId = _signedIn + "#TEST", Server = "EUW" });

        public Task PressPlayAsync()
        {
            _league = true;
            return Task.CompletedTask;
        }

        public bool IsInFront() => true;
        public void BringToFront(LoginScreen screen) { }

        public async Task<bool> TypeSignInAsync(LoginScreen screen, string username, char[] password)
        {
            await Task.Delay(1000);
            _signedIn = username;
            return true;
        }
    }
}
#endif
