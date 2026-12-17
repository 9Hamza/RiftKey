using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace RiftKey
{
    internal sealed class RiotClient : IRiotClient
    {
        private static readonly HashSet<string> RiotProcesses = Names(
            "LeagueClient", "LeagueClientUx", "LeagueClientUxRender", "League of Legends",
            "LeagueCrashHandler", "LeagueCrashHandler64",
            "RiotClientServices", "RiotClientUx", "RiotClientUxRender", "Riot Client", "RiotClientCrashHandler",
            "VALORANT", "VALORANT-Win64-Shipping", "LoR");
        private static readonly HashSet<string> LoginProcesses = Names("Riot Client", "RiotClientUx");
        private static readonly HashSet<string> GameProcesses = Names("League of Legends", "VALORANT-Win64-Shipping");
        private static readonly HashSet<string> LeagueProcesses = Names("LeagueClient", "LeagueClientUx");
        private static readonly HashSet<string> ServiceProcess = Names("RiotClientServices");
        private static readonly HashSet<string> LeagueWindowProcess = Names("LeagueClientUx");

        // Where the Riot Client remembers who is signed in
        private static readonly string[] SessionItems =
        {
            @"Data\RiotGamesPrivateSettings.yaml", @"Data\RiotClientPrivateSettings.yaml", @"Data\Cookies", @"Data\Sessions"
        };

        private const int CloseTimeoutMs = 20000, HandleReleaseMs = 1000, KeyGapMs = 12, ShortcutGapMs = 60;

        private static readonly string Base = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riot Games", "Riot Client");

        private readonly Log _log;

        public RiotClient(Log log) => _log = log;

        private static HashSet<string> Names(params string[] names) => new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        // ---- Processes ----

        private static List<Process> Running(HashSet<string> names)
        {
            var found = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                if (names.Contains(SafeName(p))) found.Add(p);
                else p.Dispose();
            }
            return found;
        }

        private static string SafeName(Process p)
        {
            try { return p.ProcessName; }
            catch (InvalidOperationException) { return ""; } // it just exited
        }

        private static bool AnyRunning(HashSet<string> names)
        {
            var found = Running(names);
            found.ForEach(p => p.Dispose());
            return found.Count > 0;
        }

        public bool IsGameRunning() => AnyRunning(GameProcesses);
        public bool IsLeagueRunning() => AnyRunning(LeagueProcesses);

        public Task CloseEverythingAsync() => Task.Run(async () =>
        {
            var running = Running(RiotProcesses);
            if (running.Count == 0) return;
            _log.Write($"Closing {running.Count} Riot processes");
            foreach (var p in running)
            {
                using (p)
                {
                    try { p.Kill(); }
                    catch (InvalidOperationException) { } // already gone
                    catch (Win32Exception ex) { _log.Write($"Could not close a Riot process: {ex.Message}"); }
                }
            }
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < CloseTimeoutMs && AnyRunning(RiotProcesses)) await Task.Delay(300);
            await Task.Delay(HandleReleaseMs); // let Windows release file handles
        });

        public void ClearSession()
        {
            foreach (var path in SessionItems.Select(i => Path.Combine(Base, i)))
            {
                try
                {
                    if (Directory.Exists(path)) Directory.Delete(path, true);
                    else if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _log.Write($"Could not clear {Path.GetFileName(path)}: {ex.Message}");
                }
            }
        }

        public void Launch(string riotClientPath)
        {
            _log.Write("Starting Riot Client for League");
            var start = new ProcessStartInfo(riotClientPath, "--launch-product=league_of_legends --launch-patchline=live")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(riotClientPath)
            };
            Process.Start(start)?.Dispose();
        }

        public static string FindExe()
        {
            var json = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Riot Games", "RiotClientInstalls.json");
            var candidates = new List<string>();
            if (File.Exists(json))
            {
                try
                {
                    var installs = Json.ParseObject(File.ReadAllText(json));
                    candidates.AddRange(new[] { "rc_default", "rc_live", "rc_beta" }.Select(k => installs.Text(k)));
                }
                // Riot's own list is unreadable, so the usual places below decide
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException) { }
            }
            candidates.Add(@"C:\Riot Games\Riot Client\RiotClientServices.exe");
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Riot Games\Riot Client\RiotClientServices.exe"));
            var found = candidates.FirstOrDefault(p => p.Length > 0 && File.Exists(p));
            return found == null ? null : Path.GetFullPath(found);
        }

        // ---- Local API: only who is signed in, and pressing Play ----

        /// <summary>Null when the Riot Client did not answer, which is normal while it starts or is signed out.</summary>
        private static Dictionary<string, object> Call(string path, string method, int timeoutMs)
        {
            var api = LocalApi.ReadLockfile(Path.Combine(Base, @"Config\lockfile"));
            if (api == null) return null;
            return LocalApi.Send(api.Value.Port, path, api.Value.Auth, method, timeoutMs) as Dictionary<string, object>;
        }

        public Task<SignedIn> GetSignedInAsync(int timeoutMs = 4000) => Task.Run(() =>
        {
            if (!AnyRunning(ServiceProcess)) return null;
            var id = Call("/entitlements/v1/token", "GET", timeoutMs).Text("subject");
            var chat = Call("/chat/v1/session", "GET", timeoutMs);
            var chatId = chat.Text("puuid");
            if (id.Length == 0 && chat.Flag("loaded")) id = chatId;
            // The League client only opens for a signed in account
            if (id.Length == 0) return AnyRunning(LeagueWindowProcess) ? new SignedIn() : null;
            if (chatId != id) return new SignedIn { Id = id };
            var name = chat.Text("game_name");
            return new SignedIn
            {
                Id = id,
                RiotId = name.Length > 0 ? $"{name}#{chat.Text("game_tag")}" : null,
                Server = Servers.FromRegion(chat.Text("region"))
            };
        });

        public Task PressPlayAsync() =>
            Task.Run(() => { Call("/product-launcher/v1/products/league_of_legends/patchlines/live", "POST", 4000); });

        // ---- The login screen ----

        public Task<LoginScreen> ReadLoginAsync() => Task.Run(() =>
        {
            var screen = new LoginScreen();
            foreach (var p in Running(LoginProcesses))
            {
                using (p)
                {
                    if (screen.IsReady) continue;
                    var window = SafeWindow(p);
                    if (window == IntPtr.Zero) continue;
                    screen.Window = window;
                    ReadFields(screen);
                }
            }
            return screen;
        });

        private static IntPtr SafeWindow(Process p)
        {
            try { return p.MainWindowHandle; }
            catch (InvalidOperationException) { return IntPtr.Zero; }
        }

        private static void ReadFields(LoginScreen screen)
        {
            try
            {
                var root = AutomationElement.FromHandle(screen.Window);
                foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, OfType(ControlType.Edit)))
                {
                    screen.Seen = true;
                    if (edit.Current.IsPassword) screen.PasswordField = screen.PasswordField ?? edit;
                    else screen.UserField = screen.UserField ?? edit;
                }
                if (screen.Seen) return;
                var anything = new OrCondition(OfType(ControlType.Button), OfType(ControlType.Text), OfType(ControlType.Hyperlink));
                screen.Seen = root.FindFirst(TreeScope.Descendants, anything) != null;
            }
            // The window is still being built or just closed; the next look a second later will tell
            catch (Exception ex) when (IsGone(ex)) { }
        }

        private static bool IsGone(Exception ex) =>
            ex is ElementNotAvailableException || ex is COMException || ex is InvalidOperationException || ex is ArgumentException;

        private static Condition OfType(ControlType type) => new PropertyCondition(AutomationElement.ControlTypeProperty, type);

        // ---- Typing ----

        public bool IsInFront()
        {
            try
            {
                using (var p = Process.GetProcessById(Native.ForegroundProcessId())) return LoginProcesses.Contains(p.ProcessName);
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        public void BringToFront(LoginScreen screen) => Native.BringToFront(screen.Window);

        public Task<bool> TypeSignInAsync(LoginScreen screen, string username, char[] password) => Task.Run(() =>
        {
            // Found but gone again means the page changed, and the keys would land somewhere unknown
            if (screen.UserField != null && !Focus(screen.UserField)) return false;
            Thread.Sleep(200);
            if (!Replace(username.ToCharArray())) return false;
            if (!Focus(screen.PasswordField) && !Guarded(() => Native.Press(Native.VkTab), ShortcutGapMs)) return false;
            Thread.Sleep(200);
            if (!Replace(password)) return false;
            Thread.Sleep(150);
            return Guarded(() => Native.Press(Native.VkReturn), ShortcutGapMs);
        });

        private static bool Focus(object field)
        {
            if (!(field is AutomationElement element)) return false;
            try { element.SetFocus(); return true; }
            catch (Exception ex) when (IsGone(ex)) { return false; }
        }

        private bool Replace(char[] text) =>
            Guarded(Native.PressCtrlA, ShortcutGapMs)
            && Guarded(() => Native.Press(Native.VkBack), ShortcutGapMs)
            && text.All(c => Guarded(() => Native.PressChar(c), KeyGapMs));

        /// <summary>The one way a key is ever pressed: only while the Riot Client is the active window.</summary>
        private bool Guarded(Action press, int pauseMs)
        {
            if (!IsInFront()) return false;
            press();
            Thread.Sleep(pauseMs);
            return true;
        }
    }
}
