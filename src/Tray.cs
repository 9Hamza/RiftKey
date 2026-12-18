using System;
using System.Drawing;
using System.Windows.Forms;

namespace RiftKey
{
    /// <summary>The icon next to the clock. RiftKey lives here while its window is closed.</summary>
    internal sealed class Tray : IDisposable
    {
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip { ShowImageMargin = false, Renderer = new ToolStripProfessionalRenderer(new DarkColors()) };

        public event Action OpenAsked, QuitAsked;

        public Tray(Icon icon)
        {
            _menu.BackColor = DarkColors.Back;
            _menu.ForeColor = Color.FromArgb(0xF9, 0xF9, 0xF9);
            _menu.Items.Add(new ToolStripMenuItem("Open RiftKey", null, (_, __) => OpenAsked?.Invoke()) { ForeColor = _menu.ForeColor });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, __) => QuitAsked?.Invoke()) { ForeColor = _menu.ForeColor });
            _icon = new NotifyIcon { Icon = icon, Text = "RiftKey", ContextMenuStrip = _menu, Visible = true };
            _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenAsked?.Invoke(); };
            _icon.BalloonTipClicked += (_, __) => OpenAsked?.Invoke();
        }

        public void Say(string title, string text) => _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.None);

        public void Dispose()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _menu.Dispose();
        }

        private sealed class DarkColors : ProfessionalColorTable
        {
            public static readonly Color Back = Color.FromArgb(0x1F, 0x1E, 0x1D);
            private static readonly Color Hover = Color.FromArgb(0x33, 0x31, 0x2F), Line = Color.FromArgb(0x33, 0x31, 0x2F);
            public override Color ToolStripDropDownBackground => Back;
            public override Color MenuBorder => Line;
            public override Color MenuItemBorder => Hover;
            public override Color MenuItemSelected => Hover;
            public override Color SeparatorDark => Line;
            public override Color SeparatorLight => Line;
            public override Color ImageMarginGradientBegin => Back;
            public override Color ImageMarginGradientMiddle => Back;
            public override Color ImageMarginGradientEnd => Back;
        }
    }
}
