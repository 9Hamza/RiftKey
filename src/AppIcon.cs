using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace RiftKey
{
    /// <summary>RiftKey's own icon, the red key. It is built into the exe, so the window, the tray and the shortcuts all show the same one.</summary>
    internal static class AppIcon
    {
        private const string Resource = "app.ico";

        /// <summary>Every size, for the window and the taskbar to choose from.</summary>
        public static Icon Full() => Load(Size.Empty);

        /// <summary>The size Windows draws next to the clock.</summary>
        public static Icon Small() => Load(SystemInformation.SmallIconSize);

        private static Icon Load(Size size)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource))
            {
                if (stream == null) return SystemIcons.Application;
                return size.IsEmpty ? new Icon(stream) : new Icon(stream, size);
            }
        }
    }
}
