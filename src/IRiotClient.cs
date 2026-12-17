using System;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>What can be seen of the Riot Client login window at one moment.</summary>
    internal sealed class LoginScreen
    {
        public IntPtr Window;
        public object UserField, PasswordField;
        /// <summary>The page could be read at all.</summary>
        public bool Seen;

        public bool IsOpen => Window != IntPtr.Zero;
        public bool IsReady => UserField != null && PasswordField != null;
    }

    /// <summary>Who is signed in. Id is null when someone is, but the Riot Client did not say who.</summary>
    internal sealed class SignedIn
    {
        public string Id, RiotId, Server;
    }

    /// <summary>Everything RiftKey does to the Riot Client. Tests and sandbox builds use a pretend one.</summary>
    internal interface IRiotClient
    {
        bool IsGameRunning();
        bool IsLeagueRunning();
        Task CloseEverythingAsync();
        void ClearSession();
        void Launch(string riotClientPath);
        Task<LoginScreen> ReadLoginAsync();
        Task<SignedIn> GetSignedInAsync(int timeoutMs = 4000);
        Task PressPlayAsync();
        bool IsInFront();
        void BringToFront(LoginScreen screen);
        /// <summary>False if the Riot Client stopped being the active window part way.</summary>
        Task<bool> TypeSignInAsync(LoginScreen screen, string username, char[] password);
    }
}
