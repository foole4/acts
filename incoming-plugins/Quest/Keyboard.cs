using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ExileCore;

namespace Quest;

/// <summary>
/// Надёжный ввод клавиш после патчей игры / ExileApi.
/// Приоритет: ExileCore.Input (обновляется вместе с API) → SendInput со сканкодами → keybd_event.
/// </summary>
public static class Keyboard
{
    private const int INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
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
    private static extern void keybd_event(byte bVk, byte bScan, int dwFlags, int dwExtraInfo);

    private const uint MAPVK_VK_TO_VSC = 0;

    public static void KeyDown(Keys key)
    {
        // 1) ExileCore Input — самый надёжный после обновлений API
        try
        {
            Input.KeyDown(key);
            return;
        }
        catch
        {
            // fallback ниже
        }

        // 2) SendInput со сканкодом (DirectInput / игры лучше видят сканкоды)
        try
        {
            ushort scan = (ushort)MapVirtualKey((uint)key, MAPVK_VK_TO_VSC);
            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = scan,
                        dwFlags = KEYEVENTF_SCANCODE | (IsExtendedKey(key) ? KEYEVENTF_EXTENDEDKEY : 0),
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) != 0)
                return;
        }
        catch { }

        // 3) Старый keybd_event
        try
        {
            keybd_event((byte)key, 0, (int)KEYEVENTF_EXTENDEDKEY, 0);
        }
        catch { }
    }

    public static void KeyUp(Keys key)
    {
        try
        {
            Input.KeyUp(key);
            return;
        }
        catch { }

        try
        {
            ushort scan = (ushort)MapVirtualKey((uint)key, MAPVK_VK_TO_VSC);
            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = scan,
                        dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP | (IsExtendedKey(key) ? KEYEVENTF_EXTENDEDKEY : 0),
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
            if (SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>()) != 0)
                return;
        }
        catch { }

        try
        {
            keybd_event((byte)key, 0, (int)(KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP), 0);
        }
        catch { }
    }

    private static bool IsExtendedKey(Keys key)
    {
        return key is Keys.Up or Keys.Down or Keys.Left or Keys.Right
            or Keys.Insert or Keys.Delete or Keys.Home or Keys.End
            or Keys.PageUp or Keys.PageDown or Keys.RControlKey or Keys.RMenu;
    }
}
