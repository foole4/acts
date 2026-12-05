using System;
using System.Runtime.InteropServices;

namespace POE2Radar.Input;

/// <summary>
/// Mouse control shared by every plugin. The cursor is placed with <c>SetCursorPos</c> only.
/// An absolute <c>SendInput</c> move was running right after that and is the step that closed the process.
/// Buttons are a separate <c>SendInput</c> with no movement flags.
/// </summary>
public static class Mouse
{
    private const int INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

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
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    /// <summary>While a plugin is aiming or clicking, the overlay must stay click-through.
    /// Otherwise the injected click hits our own window and never reaches the game.</summary>
    public static volatile bool HoldClickThrough;

    public static void Move(int x, int y)
    {
        TraceLog.Write($"Move enter {x},{y}");
        var ok = SetCursorPos(x, y);
        var now = GetCursorPos(out var p) ? $"{p.X},{p.Y}" : "unread";
        TraceLog.Write($"Move leave set={ok} cursor={now}");
    }

    public static void LeftDown() => Button(MOUSEEVENTF_LEFTDOWN);

    public static void LeftUp() => Button(MOUSEEVENTF_LEFTUP);

    public static void RightDown() => Button(MOUSEEVENTF_RIGHTDOWN);

    public static void RightUp() => Button(MOUSEEVENTF_RIGHTUP);

    public static void MiddleDown() => Button(MOUSEEVENTF_MIDDLEDOWN);

    public static void MiddleUp() => Button(MOUSEEVENTF_MIDDLEUP);

    private static void Button(uint flags)
    {
        TraceLog.Write($"Button enter 0x{flags:X} size={Marshal.SizeOf<INPUT>()}");
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            mi = new MOUSEINPUT { dwFlags = flags },
        };
        var sent = SendInput(1, [input], Marshal.SizeOf<INPUT>());
        TraceLog.Write($"Button leave sent={sent} err={Marshal.GetLastWin32Error()}");
    }
}
