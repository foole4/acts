using System;
using System.Runtime.InteropServices;
using System.Numerics;

namespace Quest
{
    internal class Mouse
    {
        public enum MouseEvents
        {
            LeftDown = 0x00000002,
            LeftUp = 0x00000004,
            MiddleDown = 0x00000020,
            MiddleUp = 0x00000040,
            Move = 0x00000001,
            Absolute = 0x00008000,
            RightDown = 0x00000008,
            RightUp = 0x00000010
        }

        private const int INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public MOUSEINPUT mi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out System.Drawing.Point lpPoint);

        [DllImport("user32.dll")]
        private static extern void mouse_event(int dwFlags, int dx, int dy, int cButtons, int dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;

        public static System.Drawing.Point GetCursorPosition()
        {
            GetCursorPos(out var lpPoint);
            return lpPoint;
        }

        public static void MoveMouse(Vector2 pos)
        {
            SetCursorPos((int)pos.X, (int)pos.Y);
        }

        /// <summary>
        /// Move cursor via SetCursorPos + absolute SendInput move (more reliable for games).
        /// </summary>
        public static void MoveMouseReliable(Vector2 pos)
        {
            int x = (int)pos.X;
            int y = (int)pos.Y;
            SetCursorPos(x, y);

            int screenW = GetSystemMetrics(SM_CXSCREEN);
            int screenH = GetSystemMetrics(SM_CYSCREEN);
            if (screenW <= 0) screenW = 1920;
            if (screenH <= 0) screenH = 1080;

            // Absolute coords are 0..65535
            int absX = (int)(x * 65535.0 / Math.Max(1, screenW - 1));
            int absY = (int)(y * 65535.0 / Math.Max(1, screenH - 1));

            var input = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE,
                    mouseData = 0,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        public static void LeftDown()
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dwFlags = MOUSEEVENTF_LEFTDOWN,
                    dwExtraInfo = IntPtr.Zero
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 0)
                mouse_event((int)MouseEvents.LeftDown, 0, 0, 0, 0);
        }

        public static void LeftUp()
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dwFlags = MOUSEEVENTF_LEFTUP,
                    dwExtraInfo = IntPtr.Zero
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 0)
                mouse_event((int)MouseEvents.LeftUp, 0, 0, 0, 0);
        }

        /// <summary>
        /// Full left click at position: move → down → up (same-tick; prefer staged call from plugin).
        /// </summary>
        public static void LeftClickAt(Vector2 pos)
        {
            MoveMouseReliable(pos);
            LeftDown();
            LeftUp();
        }

        public static void RightDown()
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dwFlags = MOUSEEVENTF_RIGHTDOWN,
                    dwExtraInfo = IntPtr.Zero
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 0)
                mouse_event((int)MouseEvents.RightDown, 0, 0, 0, 0);
        }

        public static void RightUp()
        {
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                mi = new MOUSEINPUT
                {
                    dwFlags = MOUSEEVENTF_RIGHTUP,
                    dwExtraInfo = IntPtr.Zero
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) == 0)
                mouse_event((int)MouseEvents.RightUp, 0, 0, 0, 0);
        }
    }
}
