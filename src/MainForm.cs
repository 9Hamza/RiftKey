using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RiftKey
{
    /// <summary>A plain window filled by the page. It knows nothing about accounts.</summary>
    internal sealed class MainForm : Form
    {
        private const int StartWidth = 1280, StartHeight = 720, SmallestWidth = 960, SmallestHeight = 600;
        // Reserved name that can never be a real site; every request is answered from inside the exe
        private const string Origin = "https://riftkey.example/";
        private const int DwmCloak = 13, DwmDarkOld = 19, DwmDark = 20, DwmCorners = 33, DwmBorder = 34, DwmCaption = 35, DwmText = 36;
        private const int ShowAnywayMs = 5000;
        private static readonly Color Ink = Color.FromArgb(0x0A, 0x0A, 0x0A);

        private static readonly Dictionary<string, string> MimeTypes = new Dictionary<string, string>
        {
            [".html"] = "text/html; charset=utf-8", [".css"] = "text/css; charset=utf-8",
            [".js"] = "text/javascript; charset=utf-8", [".ttf"] = "font/ttf", [".svg"] = "image/svg+xml"
        };

        private readonly WebView2 _web = new WebView2();
        private readonly AppPaths _paths;
        private bool _revealed, _startsMaximized;

        public event Action<Dictionary<string, object>> MessageReceived;

        public MainForm(AppPaths paths)
        {
            _paths = paths;
            Text = "RiftKey";
            BackColor = Ink;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            _web.Dock = DockStyle.Fill;
            _web.DefaultBackgroundColor = Ink;
            Controls.Add(_web);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Hidden but still drawing, so the first thing anyone sees is the finished page
            Native.SetDwm(Handle, DwmCloak, 1);
            if (!Native.SetDwm(Handle, DwmDark, 1)) Native.SetDwm(Handle, DwmDarkOld, 1);
            Native.SetDwm(Handle, DwmCaption, ColorRef(0x0A, 0x0A, 0x0A));
            Native.SetDwm(Handle, DwmText, ColorRef(0xF9, 0xF9, 0xF9));
            Native.SetDwm(Handle, DwmBorder, ColorRef(0x2B, 0x2A, 0x29));
            Native.SetDwm(Handle, DwmCorners, 2);
            Open(WindowPlace.Read(_paths.WindowFile));
        }

        private static int ColorRef(int r, int g, int b) => r | (g << 8) | (b << 16);

        private int Scaled(int pixels) => (int)Math.Round(pixels * Native.GetDpiForWindow(Handle) / 96.0);

        /// <summary>Where it was last time, or 1280 by 720 in the middle of the screen.</summary>
        private void Open(WindowPlace last)
        {
            var isUsable = last != null && Screen.AllScreens.Any(s => last.IsReachableOn(s.WorkingArea));
            if (isUsable) Location = last.Bounds.Location; // first, so the scaling is that screen's
            var area = Screen.FromHandle(Handle).WorkingArea;
            SetSmallest(area);
            if (isUsable) Bounds = last.Bounds;
            else
            {
                ClientSize = new Size(Scaled(StartWidth), Scaled(StartHeight));
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            }
            _startsMaximized = isUsable && last.IsMaximized;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_startsMaximized) WindowState = FormWindowState.Maximized; // any earlier and Windows Forms forgets it
        }

        private void SetSmallest(Rectangle area) => MinimumSize =
            new Size(Math.Min(Scaled(SmallestWidth), area.Width), Math.Min(Scaled(SmallestHeight), area.Height));

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || !_revealed) return;
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            new WindowPlace(bounds, WindowState == FormWindowState.Maximized).Write(_paths.WindowFile);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WmDpiChanged)
            {
                var to = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
                SetSmallest(Screen.FromRectangle(Rectangle.FromLTRB(to.Left, to.Top, to.Right, to.Bottom)).WorkingArea);
                Native.MoveTo(Handle, to);
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        public async Task StartAsync()
        {
            var loader = Path.Combine(_paths.Local, "loader");
            Directory.CreateDirectory(loader);
            WriteLoader(Path.Combine(loader, "WebView2Loader.dll"));
            CoreWebView2Environment.SetLoaderDllFolderPath(loader);

            var environment = await CoreWebView2Environment.CreateAsync(null, _paths.WebViewData);
            await _web.EnsureCoreWebView2Async(environment);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDefaultContextMenusEnabled = s.AreDevToolsEnabled = s.IsZoomControlEnabled = s.IsPinchZoomEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = s.IsStatusBarEnabled = s.IsSwipeNavigationEnabled = false;
            s.IsPasswordAutosaveEnabled = s.IsGeneralAutofillEnabled = false;
            s.AreHostObjectsAllowed = false;
            _web.AllowExternalDrop = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                // Champion pictures come from Riot's image server. Everything else is answered from inside the exe.
                if (e.ResourceContext == CoreWebView2WebResourceContext.Image && OpGg.IsIconUrl(e.Request.Uri)) return;
                e.Response = Respond(environment, e.Request.Uri);
            };
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.WebMessageReceived += (_, e) =>
            {
                if (e.Source.StartsWith(Origin, StringComparison.Ordinal)) MessageReceived?.Invoke(Json.ParseObject(e.WebMessageAsJson));
            };
            core.Navigate(Origin + "index.html");
            RevealSoon();
        }

        private static void WriteLoader(string file)
        {
            var bytes = Program.ReadResource("lib/WebView2Loader.dll");
            if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(bytes)) File.WriteAllBytes(file, bytes);
        }

        private static CoreWebView2WebResourceResponse Respond(CoreWebView2Environment environment, string uri)
        {
            var path = uri.StartsWith(Origin, StringComparison.Ordinal) ? new Uri(uri).AbsolutePath.TrimStart('/') : "";
            var bytes = path.Length > 0 ? Program.ReadResource("ui/" + path) : null;
            if (bytes == null || !MimeTypes.TryGetValue(Path.GetExtension(path), out var mime))
                return environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            return environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                $"Content-Type: {mime}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
        }

        public void Post(object message)
        {
            if (!IsDisposed && _web.CoreWebView2 != null) _web.CoreWebView2.PostWebMessageAsJson(Json.Compact(message));
        }

        /// <summary>Called once the page has drawn its first frame.</summary>
        public void Reveal()
        {
            if (_revealed || IsDisposed) return;
            _revealed = true;
            Native.SetDwm(Handle, DwmCloak, 0);
            Activate();
            _web.Focus();
        }

        private async void RevealSoon()
        {
            await Task.Delay(ShowAnywayMs);
            Reveal(); // a page that never reports in must not leave an invisible app running
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_web.CoreWebView2 == null) return;
            _web.CoreWebView2.MemoryUsageTargetLevel = WindowState == FormWindowState.Minimized
                ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
    }
}
