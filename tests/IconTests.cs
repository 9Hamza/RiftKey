using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace RiftKey.Tests
{
    public class IconTests
    {
        [Fact]
        public void The_key_icon_is_built_in_at_window_and_tray_sizes()
        {
            using (var full = AppIcon.Full())
            using (var large = new Icon(full, 48, 48))
            using (var small = AppIcon.Small())
            {
                Assert.Equal(48, large.Width);
                Assert.Equal(SystemInformation.SmallIconSize, small.Size);
                using (var picture = large.ToBitmap()) Assert.True(RedPixels(picture) > 200, "the key is RiftKey's red");
            }
        }

        private static int RedPixels(Bitmap picture)
        {
            var red = 0;
            for (var x = 0; x < picture.Width; x++)
                for (var y = 0; y < picture.Height; y++)
                {
                    var p = picture.GetPixel(x, y);
                    if (p.R > 150 && p.G < 100 && p.B < 100) red++;
                }
            return red;
        }

        [Fact]
        public void The_exe_carries_the_same_icon_for_shortcuts()
        {
            using (var fromExe = Icon.ExtractAssociatedIcon(typeof(AppIcon).Assembly.Location))
            using (var picture = fromExe.ToBitmap())
            {
                var red = RedPixels(picture);
                Assert.True(red > 40, $"{red} red pixels");
            }
        }
    }
}
