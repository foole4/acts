using System;
using System.Runtime.InteropServices;

namespace POE2Radar.Input;

/// <summary>
/// Key control shared by every plugin. Scancode <c>SendInput</c> first, then <c>keybd_event</c>
/// when that reports nothing sent. No ExileCore dependency.
/// </summary>
public static class Keyboard
{
    private const int INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion U;
    }

    /// <summary>32-byte payload so the whole INPUT is 40 bytes on x64, which is what SendInput requires.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    public static void KeyDown(int vk) => Send(vk, up: false);

    public static void KeyUp(int vk) => Send(vk, up: true);

    public static void Tap(int vk)
    {
        KeyDown(vk);
        KeyUp(vk);
    }

    /// <summary>Type characters as Unicode keystrokes. Control characters are skipped.</summary>
    public static void TypeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        const uint unicode = 0x0004;
        var inputs = new INPUT[text.Length * 2];
        var n = 0;
        foreach (var ch in text)
        {
            if (char.IsControl(ch)) continue;
            inputs[n++] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = unicode } },
            };
            inputs[n++] = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = unicode | KEYEVENTF_KEYUP } },
            };
        }
        if (n == 0) return;
        if (n != inputs.Length) Array.Resize(ref inputs, n);
        SendInput((uint)n, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void Send(int vk, bool up)
    {
        if (vk is < 1 or > 255) return;
        var scan = (ushort)MapVirtualKey((uint)vk, MAPVK_VK_TO_VSC);
        var flags = KEYEVENTF_SCANCODE;
        if (up) flags |= KEYEVENTF_KEYUP;
        if (IsExtended(vk)) flags |= KEYEVENTF_EXTENDEDKEY;

        var sent = 0u;
        if (scan != 0)
        {
            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wScan = scan, dwFlags = flags } },
            };
            sent = SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }
        if (sent == 0)
            keybd_event((byte)vk, (byte)scan, flags, UIntPtr.Zero);
    }

    private static bool IsExtended(int vk) => vk is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28
        or 0x2D or 0x2E or 0x6F or 0xA3 or 0xA5;
}
