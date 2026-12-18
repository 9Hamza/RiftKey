using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace RiftKey
{
    internal static class Program
    {
#if SANDBOX
        private const string MutexName = @"Local\RiftKey.sandbox";
#else
        // The PowerShell version holds the same name, so the two never run at once
        private const string MutexName = @"Local\RiftKey.v1";
#endif

        private const string ShowName = MutexName + ".show";

        public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        private static string Self => Assembly.GetExecutingAssembly().Location;

        [STAThread]
        private static void Main(string[] args)
        {
            var startHidden = Array.IndexOf(args, RegistryAutoStart.TrayArgument) >= 0;
            AppDomain.CurrentDomain.AssemblyResolve += LoadEmbedded;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string startInstead = null;
            using (var mutex = new Mutex(false, MutexName))
            {
                if (!TryTake(mutex))
                {
                    if (!startHidden) ShowRunningCopy();
                    return;
                }
                try { startInstead = Run(startHidden); }
                catch (Exception ex)
                {
                    MessageBox.Show($"RiftKey hit an error: {ex.Message}", "RiftKey", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { mutex.ReleaseMutex(); }
            }
            if (startInstead == null) return;
            try { Process.Start(new ProcessStartInfo(startInstead, startHidden ? RegistryAutoStart.TrayArgument : "") { UseShellExecute = false })?.Dispose(); }
            catch (Win32Exception ex)
            {
                MessageBox.Show($"RiftKey could not start from {startInstead}: {ex.Message}", "RiftKey", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

#if !SANDBOX
        private static bool AskToStartOver(string missing) => MessageBox.Show(
            $"Your RiftKey folder is missing:\n{missing}\n\nIf it is on a drive that is not connected, press No, connect it and open RiftKey again.\n\nStart over without those accounts?",
            "RiftKey", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
#endif

        private static bool TryTake(Mutex mutex)
        {
            try { return mutex.WaitOne(0); }
            catch (AbandonedMutexException) { return true; } // the last copy crashed; it is ours now
        }

        /// <summary>Returns the installed exe to start in place of this one, or null once the window has closed.</summary>
        private static string Run(bool startHidden)
        {
#if SANDBOX
            var root = Environment.GetEnvironmentVariable("RIFTKEY_SANDBOX");
            if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("Set RIFTKEY_SANDBOX to a throwaway folder.");
            var paths = new AppPaths(Path.Combine(root, "local"), Path.Combine(root, "home"));
            var log = new Log(paths);
#else
            var paths = AppPaths.Find(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AskToStartOver);
            if (paths == null) return null;
            var log = new Log(paths);
            var installed = Installer.Install(paths, log, Self);
            if (installed != null) return installed;
            Installer.RemoveLeftover(paths, log, Self);
#endif
            log.Write($"Starting version {Version}");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => log.Error("UI error", e.Exception);
            Open(paths, log, startHidden);
            return null;
        }

        // Kept apart so nothing here needs WebView2 before LoadEmbedded is listening
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Open(AppPaths paths, Log log, bool startHidden)
        {
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName))
            using (var app = new App(paths, log, Self, show)) app.Run(startHidden);
        }

        /// <summary>The libraries live inside the exe, so there is only one file to keep.</summary>
        private static Assembly LoadEmbedded(object sender, ResolveEventArgs e)
        {
            var bytes = ReadResource($"lib/{new AssemblyName(e.Name).Name}.dll");
            return bytes == null ? null : Assembly.Load(bytes);
        }

        public static byte[] ReadResource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) return null;
                using (var copy = new MemoryStream())
                {
                    stream.CopyTo(copy);
                    return copy.ToArray();
                }
            }
        }

        private static void ShowRunningCopy()
        {
            // A copy sitting in the tray has no window to find, so it listens for this instead
            if (EventWaitHandle.TryOpenExisting(ShowName, out var show))
            {
                using (show) show.Set();
                return;
            }
            // By process too, since a File Explorer window on a folder called RiftKey has the same title
            var window = Native.FindWindow("RiftKey", id =>
            {
                try
                {
                    using (var p = Process.GetProcessById(id))
                        return p.ProcessName.Equals("RiftKey", StringComparison.OrdinalIgnoreCase)
                               || p.ProcessName.Equals("powershell", StringComparison.OrdinalIgnoreCase);
                }
                catch (ArgumentException) { return false; }
                catch (InvalidOperationException) { return false; }
            });
            if (window != IntPtr.Zero) Native.BringToFront(window);
        }
    }
}
