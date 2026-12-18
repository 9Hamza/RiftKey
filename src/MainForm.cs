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
        private readonly CaptionButtons _buttons;
        private bool _revealed, _startsMaximized, _quitting;
        // Windows Forms still believes in a title bar and adds its height back each time the window is restored
        // or shown again, so the real size is remembered here and put back
        private Rectangle _normal;
        private bool _settling;
        private FormWindowState _lastState = FormWindowState.Normal;

        /// <summary>The window was closed to the tray, not ended.</summary>
        public event Action HiddenToTray;
        /// <summary>False on an older WebView2, where the page asks for window drags itself.</summary>
        public bool NativeDrag { get; private set; }

        public event Action<Dictionary<string, object>> MessageReceived;

        public MainForm(AppPaths paths)
        {
            _paths = paths;
            Text = "RiftKey";
            BackColor = Ink;
            AutoScaleMode = AutoScaleMode.None;
            Icon = AppIcon.Full();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            _buttons = new CaptionButtons(this);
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
            Native.FrameChanged(Handle); // from here on the page owns the strip where the title bar was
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
                // The page gets everything but the unseen resize border on the left, right and bottom
                var frame = Native.FrameThickness(Handle);
                Size = new Size(Scaled(StartWidth) + 2 * frame, Scaled(StartHeight) + frame);
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            }
            _startsMaximized = isUsable && last.IsMaximized;
            _normal = Bounds;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (_startsMaximized) WindowState = FormWindowState.Maximized; // any earlier and Windows Forms forgets it
        }

        private void SetSmallest(Rectangle area) => MinimumSize =
            new Size(Math.Min(Scaled(SmallestWidth), area.Width), Math.Min(Scaled(SmallestHeight), area.Height));

        /// <summary>Really ends the app. Closing the window any other way only hides it to the tray.</summary>
        public void Quit()
        {
            _quitting = true;
            Close();
        }

        public void HideToTray()
        {
            if (!Visible) return;
            SavePlace();
            Hide();
            HiddenToTray?.Invoke();
        }

        public void ShowFromTray()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = _startsMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
            Native.BringToFront(Handle);
            _web.Focus();
        }

        private void SavePlace()
        {
            if (!_revealed || !Visible) return;
            new WindowPlace(_normal, WindowState == FormWindowState.Maximized).Write(_paths.WindowFile);
        }

        private void PutBackSoon()
        {
            if (_normal.IsEmpty || !IsHandleCreated) return;
            _settling = true; // sizes seen until then are Windows Forms' wrong ones
            BeginInvoke((Action)(() =>
            {
                if (WindowState == FormWindowState.Normal && Bounds != _normal) Bounds = _normal;
                _settling = false;
            }));
        }

        private void FollowSize()
        {
            var state = WindowState;
            var changed = state != _lastState;
            _lastState = state;
            if (state != FormWindowState.Normal || !Visible) return;
            if (changed) PutBackSoon();
            else if (!_settling) _normal = Bounds;
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (IsHandleCreated && !_settling && WindowState == FormWindowState.Normal && Visible && _lastState == FormWindowState.Normal) _normal = Bounds;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) PutBackSoon();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
            if (!e.Cancel) SavePlace();
        }

        protected override void OnPaint(PaintEventArgs e) => _buttons.Paint(e.Graphics);

        /// <summary>The page fills the window except where the three buttons are, which Windows must see as the window's own.</summary>
        private void CutOutButtons()
        {
            var old = _web.Region;
            var region = new Region(new Rectangle(Point.Empty, _web.Size));
            region.Exclude(_buttons.Bounds);
            _web.Region = region;
            old?.Dispose();
            Invalidate(_buttons.Bounds);
        }

        public void SetBackdrop(Color color)
        {
            _buttons.Backdrop = color;
            Invalidate(_buttons.Bounds);
        }

        public void StartMoveOrSize(int edge)
        {
            if (WindowState == FormWindowState.Maximized && edge != 0) return;
            Native.StartMoveOrSize(Handle, edge);
        }

        public void ToggleMaximize() =>
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;

        private static Point PointIn(IntPtr lParam) => new Point(unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)));

        /// <summary>True if the message was about the three buttons and needs nothing more.</summary>
        private bool HandleButtons(ref Message m)
        {
            var code = (int)(long)m.WParam;
            var isButton = code == CaptionButtons.HitMinimize || code == CaptionButtons.HitMaximize || code == CaptionButtons.HitClose;
            switch (m.Msg)
            {
                case Native.WmNcMouseMove:
                    _buttons.SetHover(isButton ? code : 0);
                    if (isButton) Native.WatchNonClientLeave(Handle);
                    return false;
                case Native.WmNcMouseLeave:
#if SANDBOX
                    // Lets a test look at a hovered button without moving the real mouse
                    if (Environment.GetEnvironmentVariable("RIFTKEY_HOLD_HOVER") == "1") return false;
#endif
                    _buttons.SetHover(0);
                    _buttons.SetPressed(0);
                    return false;
                case Native.WmNcLeftDown:
                case Native.WmNcLeftDouble:
                    if (!isButton) return false;
                    _buttons.SetPressed(code);
                    return true;
                case Native.WmNcLeftUp:
                    if (!isButton) return false;
                    var wasPressed = _buttons.Pressed == code;
                    _buttons.SetPressed(0);
                    if (!wasPressed) return true;
                    if (code == CaptionButtons.HitMinimize) WindowState = FormWindowState.Minimized;
                    else if (code == CaptionButtons.HitMaximize) ToggleMaximize();
                    else Close();
                    return true;
                default:
                    return false;
            }
        }

        private void HitTest(ref Message m)
        {
            base.WndProc(ref m);
            if ((int)(long)m.Result != Native.HitClient) return;
            var point = PointToClient(PointIn(m.LParam));
            var code = _buttons.HitTest(point);
            if (code == 0) return;
            // The very top still resizes, as it does on any window
            if (WindowState == FormWindowState.Normal && point.Y < Scaled(4))
                code = point.X >= ClientSize.Width - Scaled(6) ? Native.HitTopRight : Native.HitTop;
            m.Result = (IntPtr)code;
        }

        /// <summary>Keeps the frame Windows resizes by on three sides and gives the title bar's strip to the page.</summary>
        private void TakeTitleBar(ref Message m)
        {
            var before = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
            base.WndProc(ref m);
            var after = (Native.Rect)Marshal.PtrToStructure(m.LParam, typeof(Native.Rect));
            after.Top = before.Top + (Native.IsZoomed(Handle) ? Native.FrameThickness(Handle) : 0);
            Marshal.StructureToPtr(after, m.LParam, false);
            m.Result = IntPtr.Zero;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WmNcCalcSize && m.WParam != IntPtr.Zero) { TakeTitleBar(ref m); return; }
            if (m.Msg == Native.WmNcHitTest) { HitTest(ref m); return; }
            if (HandleButtons(ref m)) { m.Result = IntPtr.Zero; return; }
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
            try
            {
                // Lets the page mark its top strip as the part that drags the window
                s.IsNonClientRegionSupportEnabled = true;
                NativeDrag = true;
            }
            catch (Exception ex) when (ex is NotImplementedException || ex is InvalidCastException || ex is COMException) { }
            _web.AllowExternalDrop = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                // Champion pictures come from Riot's image server. Everything else is answered from inside the exe.
                if (e.ResourceContext == CoreWebView2WebResourceContext.Image && Pictures.IsAllowed(e.Request.Uri)) return;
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

#if SANDBOX
        // A test run must not take the keyboard away from whoever is using the PC
        private static bool IsQuiet => Environment.GetEnvironmentVariable("RIFTKEY_QUIET") == "1";
        protected override bool ShowWithoutActivation => IsQuiet;
#endif

        /// <summary>Called once the page has drawn its first frame.</summary>
        public void Reveal()
        {
            if (_revealed || IsDisposed) return;
            _revealed = true;
            Native.SetDwm(Handle, DwmCloak, 0);
            if (!Visible) return; // started in the tray
#if SANDBOX
            if (IsQuiet) return;
#endif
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
            if (IsHandleCreated) { CutOutButtons(); FollowSize(); }
            Post(new { type = "window", maximized = WindowState == FormWindowState.Maximized });
            if (_web.CoreWebView2 == null) return;
            _web.CoreWebView2.MemoryUsageTargetLevel = WindowState == FormWindowState.Minimized
                ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        }
    }
}
