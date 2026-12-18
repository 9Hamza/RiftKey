using System;
using System.Runtime.InteropServices;
using System.Text;

namespace RiftKey
{
    internal static class Native
    {
        public const int WmDpiChanged = 0x02E0, WmNcCalcSize = 0x0083, WmNcHitTest = 0x0084, WmNcMouseMove = 0x00A0;
        public const int WmNcLeftDown = 0x00A1, WmNcLeftUp = 0x00A2, WmNcLeftDouble = 0x00A3, WmNcMouseLeave = 0x02A2;
        public const int HitClient = 1, HitTop = 12, HitTopLeft = 13, HitTopRight = 14;
        private const int WmSysCommand = 0x0112, ScSize = 0xF000, ScMove = 0xF010, HitCaption = 2;
        private const int MetricFrameY = 33, MetricPaddedBorder = 92;
        private const uint SwpNoMove = 0x0002, SwpNoSize = 0x0001, SwpFrameChanged = 0x0020, TrackLeave = 0x0002, TrackNonClient = 0x0010;
        public const ushort VkBack = 0x08, VkTab = 0x09, VkReturn = 0x0D, VkControl = 0x11, VkA = 0x41;
        private const int SwRestore = 9;
        private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;
        private const uint KeyUp = 0x0002, KeyUnicode = 0x0004, InputKeyboard = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

        // 40 bytes on x64, the size SendInput insists on
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        private struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public KeyboardInput Key;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrackEvent { public int Size; public uint Flags; public IntPtr Window; public uint HoverTime; }

        private delegate bool EnumProc(IntPtr hwnd, IntPtr param);

        [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TrackEvent track);
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static int ForegroundProcessId() => ProcessIdOf(GetForegroundWindow());

        public static void MoveTo(IntPtr hwnd, Rect to) =>
            SetWindowPos(hwnd, IntPtr.Zero, to.Left, to.Top, to.Right - to.Left, to.Bottom - to.Top, SwpNoZOrder | SwpNoActivate);

        /// <summary>The hidden border Windows adds around a maximized window, which would otherwise cut the top off.</summary>
        public static int FrameThickness(IntPtr hwnd)
        {
            var dpi = GetDpiForWindow(hwnd);
            return GetSystemMetricsForDpi(MetricFrameY, dpi) + GetSystemMetricsForDpi(MetricPaddedBorder, dpi);
        }

        /// <summary>Makes Windows ask again how much of the window is frame.</summary>
        public static void FrameChanged(IntPtr hwnd) =>
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

        public static void WatchNonClientLeave(IntPtr hwnd)
        {
            var track = new TrackEvent { Size = Marshal.SizeOf(typeof(TrackEvent)), Flags = TrackLeave | TrackNonClient, Window = hwnd };
            TrackMouseEvent(ref track);
        }

        /// <summary>Hands the mouse to Windows to resize from an edge (a hit code) or to move the window (0).</summary>
        public static void StartMoveOrSize(IntPtr hwnd, int edge)
        {
            ReleaseCapture();
            var command = edge == 0 ? ScMove + HitCaption : ScSize + (edge == HitTop ? 3 : edge == HitTopLeft ? 4 : 5);
            PostMessage(hwnd, WmSysCommand, (IntPtr)command, IntPtr.Zero);
        }

        private static int ProcessIdOf(IntPtr hwnd)
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            return (int)pid;
        }

        public static void BringToFront(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
            SetForegroundWindow(hwnd);
        }

        /// <summary>First visible window with this exact title whose process passes the test.</summary>
        public static IntPtr FindWindow(string title, Func<int, bool> processMatches)
        {
            var found = IntPtr.Zero;
            EnumWindows((hwnd, _) =>
            {
                var text = new StringBuilder(title.Length + 2);
                GetWindowText(hwnd, text, text.Capacity);
                if (text.ToString() != title || !IsWindowVisible(hwnd) || !processMatches(ProcessIdOf(hwnd))) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Returns false on Windows versions without this attribute, which only means a plainer title bar.</summary>
        public static bool SetDwm(IntPtr hwnd, int attribute, int value) =>
            DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) == 0;

        public static void PressCtrlA() =>
            Send(Vk(VkControl), Vk(VkA), Vk(VkA, true), Vk(VkControl, true));

        public static void Press(ushort key) => Send(Vk(key), Vk(key, true));

        public static void PressChar(char c) => Send(Unicode(c), Unicode(c, true));

        private static Input Vk(ushort key, bool up = false) =>
            new Input { Type = InputKeyboard, Key = new KeyboardInput { Vk = key, Flags = up ? KeyUp : 0 } };

        private static Input Unicode(char c, bool up = false) =>
            new Input { Type = InputKeyboard, Key = new KeyboardInput { Scan = c, Flags = KeyUnicode | (up ? KeyUp : 0) } };

        private static void Send(params Input[] inputs)
        {
            var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input)));
            if (sent != inputs.Length) throw new InvalidOperationException("Windows blocked the typing.");
        }
    }
}
