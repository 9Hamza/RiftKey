using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RiftKey
{
    /// <summary>
    /// RiftKey's own minimize, maximize and close buttons. Windows draws them, not the page, because only a
    /// spot the window itself answers for can show the Windows 11 snap layouts.
    /// </summary>
    internal sealed class CaptionButtons : IDisposable
    {
        public const int HitMinimize = 8, HitMaximize = 9, HitClose = 20;
        private const int ButtonWidth = 44, StripHeight = 34, ChipInsetX = 5, ChipInsetY = 5, ChipCorner = 7, Glyph = 10;
        private const double FadeMs = 110;
        private static readonly int[] Codes = { HitMinimize, HitMaximize, HitClose };
        private static readonly Color Muted = Color.FromArgb(0xAD, 0xAC, 0xAA), Chalk = Color.FromArgb(0xF9, 0xF9, 0xF9);
        private static readonly Color Red = Color.FromArgb(0xD1, 0x36, 0x3A), RedPressed = Color.FromArgb(0xA8, 0x29, 0x2D);

        private readonly Form _form;
        private readonly Timer _timer = new Timer { Interval = 15 };
        private readonly double[] _glow = new double[Codes.Length];
        private int _hover, _pressed;
        private DateTime _last;

        /// <summary>What the page shows behind the buttons, so they sit on it without a visible box.</summary>
        public Color Backdrop = Color.FromArgb(0x0A, 0x0A, 0x0A);

        public CaptionButtons(Form form)
        {
            _form = form;
            _timer.Tick += (_, __) => Step();
        }

        public void Dispose() => _timer.Dispose();

        private double Scale => Native.GetDpiForWindow(_form.Handle) / 96.0;
        private int Px(double value) => (int)Math.Round(value * Scale);

        public Rectangle Bounds
        {
            get
            {
                var width = Px(ButtonWidth * Codes.Length);
                return new Rectangle(_form.ClientSize.Width - width, 0, width, Px(StripHeight));
            }
        }

        private Rectangle ButtonAt(int index)
        {
            var all = Bounds;
            var width = Px(ButtonWidth);
            return new Rectangle(all.Left + index * width, all.Top, width, all.Height);
        }

        /// <summary>The Windows hit code for a point in the window, or 0 outside the buttons.</summary>
        public int HitTest(Point point)
        {
            for (var i = 0; i < Codes.Length; i++)
                if (ButtonAt(i).Contains(point)) return Codes[i];
            return 0;
        }

        public int Pressed => _pressed;

        public void SetHover(int code)
        {
            if (_hover == code) return;
            _hover = code;
            Animate();
        }

        public void SetPressed(int code)
        {
            if (_pressed == code) return;
            _pressed = code;
            _form.Invalidate(Bounds);
        }

        private void Animate()
        {
            if (_timer.Enabled) return;
            _last = DateTime.UtcNow;
            _timer.Start();
        }

        private void Step()
        {
            var now = DateTime.UtcNow;
            var change = (now - _last).TotalMilliseconds / FadeMs;
            _last = now;
            var moving = false;
            for (var i = 0; i < Codes.Length; i++)
            {
                var target = _hover == Codes[i] ? 1.0 : 0.0;
                if (Math.Abs(_glow[i] - target) < 0.001) { _glow[i] = target; continue; }
                _glow[i] = target > _glow[i] ? Math.Min(target, _glow[i] + change) : Math.Max(target, _glow[i] - change);
                moving = true;
            }
            if (!moving) _timer.Stop();
            if (!_form.IsDisposed) _form.Invalidate(Bounds);
        }

        public void Paint(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (var back = new SolidBrush(Backdrop)) g.FillRectangle(back, Bounds);
            for (var i = 0; i < Codes.Length; i++) PaintButton(g, i);
        }

        private void PaintButton(Graphics g, int index)
        {
            var code = Codes[index];
            var glow = _glow[index];
            var isPressed = _pressed == code && _hover == code;
            var chip = ButtonAt(index);
            chip.Inflate(-Px(ChipInsetX), -Px(ChipInsetY));

            var fill = code == HitClose
                ? Color.FromArgb((int)(255 * glow), isPressed ? RedPressed : Red)
                : Color.FromArgb((int)(255 * glow * (isPressed ? 0.17 : 0.10)), Chalk);
            if (fill.A > 0)
                using (var path = Rounded(chip, Px(ChipCorner)))
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);

            var size = (float)(Glyph * Scale * (isPressed ? 0.86 : 1));
            var box = new RectangleF(chip.Left + (chip.Width - size) / 2f, chip.Top + (chip.Height - size) / 2f, size, size);
            using (var pen = new Pen(Mix(Muted, Chalk, glow), (float)(1.3 * Scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                DrawGlyph(g, pen, code, box);
        }

        private void DrawGlyph(Graphics g, Pen pen, int code, RectangleF box)
        {
            var corner = (float)(2.2 * Scale);
            if (code == HitMinimize)
            {
                var y = box.Top + box.Height * 0.78f;
                g.DrawLine(pen, box.Left, y, box.Right, y);
            }
            else if (code == HitClose)
            {
                g.DrawLine(pen, box.Left, box.Top, box.Right, box.Bottom);
                g.DrawLine(pen, box.Right, box.Top, box.Left, box.Bottom);
            }
            else if (_form.WindowState != FormWindowState.Maximized)
            {
                using (var path = Rounded(box, corner)) g.DrawPath(pen, path);
            }
            else
            {
                // Two stacked windows: the front one whole, the back one peeking out
                var shift = box.Width * 0.24f;
                var front = new RectangleF(box.Left, box.Top + shift, box.Width - shift, box.Height - shift);
                using (var path = Rounded(front, corner)) g.DrawPath(pen, path);
                using (var back = new GraphicsPath())
                {
                    back.AddLine(box.Left + shift, box.Top + shift * 0.35f, box.Left + shift, box.Top + corner);
                    back.AddArc(box.Left + shift, box.Top, corner * 2, corner * 2, 180, 90);
                    back.AddArc(box.Right - corner * 2, box.Top, corner * 2, corner * 2, 270, 90);
                    back.AddArc(box.Right - corner * 2, box.Bottom - shift - corner * 2, corner * 2, corner * 2, 0, 90);
                    back.AddLine(box.Right - corner, box.Bottom - shift, box.Right - shift * 0.35f, box.Bottom - shift);
                    g.DrawPath(pen, back);
                }
            }
        }

        private static Color Mix(Color from, Color to, double amount) => Color.FromArgb(
            (int)(from.R + (to.R - from.R) * amount), (int)(from.G + (to.G - from.G) * amount), (int)(from.B + (to.B - from.B) * amount));

        private static GraphicsPath Rounded(RectangleF box, float corner)
        {
            var d = corner * 2;
            var path = new GraphicsPath();
            path.AddArc(box.Left, box.Top, d, d, 180, 90);
            path.AddArc(box.Right - d, box.Top, d, d, 270, 90);
            path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
            path.AddArc(box.Left, box.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
