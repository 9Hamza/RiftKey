using System;
using System.Drawing;
using System.IO;
using System.Linq;

namespace RiftKey
{
    /// <summary>Where the window was when it closed. Losing it only means starting at the usual size again.</summary>
    internal sealed class WindowPlace
    {
        private const int GrabWidth = 120, GrabHeight = 30;

        public Rectangle Bounds { get; }
        public bool IsMaximized { get; }

        public WindowPlace(Rectangle bounds, bool isMaximized)
        {
            Bounds = bounds;
            IsMaximized = isMaximized;
        }

        /// <summary>True if enough of the title bar is on this screen to drag it. Screens come and go between visits.</summary>
        public bool IsReachableOn(Rectangle area)
        {
            var bar = Rectangle.Intersect(area, new Rectangle(Bounds.Left, Bounds.Top, Bounds.Width, GrabHeight));
            return bar.Width >= GrabWidth && bar.Height >= GrabHeight / 2;
        }

        public static WindowPlace Read(string file)
        {
            try
            {
                var n = File.ReadAllText(file).Split(' ').Select(int.Parse).ToArray();
                return n.Length == 5 && n[2] > 0 && n[3] > 0 ? new WindowPlace(new Rectangle(n[0], n[1], n[2], n[3]), n[4] == 1) : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is OverflowException) { return null; }
        }

        public void Write(string file)
        {
            try { File.WriteAllText(file, $"{Bounds.X} {Bounds.Y} {Bounds.Width} {Bounds.Height} {(IsMaximized ? 1 : 0)}"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } // not worth a word while closing
        }
    }
}
