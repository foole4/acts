namespace POE2Radar.Overlay.Input;

/// <summary>
/// Plugin input. Movement and buttons are <see cref="POE2Radar.Input.Mouse"/> and
/// <see cref="POE2Radar.Input.Keyboard"/> in the Utils folder. Callers must already know the game is focused.
/// </summary>
internal static class GameInput
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>True while a plugin owns the cursor. The overlay stays click-through for that time.</summary>
    public static bool HoldClickThrough
    {
        get => POE2Radar.Input.Mouse.HoldClickThrough;
        set => POE2Radar.Input.Mouse.HoldClickThrough = value;
    }

    public static void KeyDown(ushort vk) => POE2Radar.Input.Keyboard.KeyDown(vk);

    public static void KeyUp(ushort vk) => POE2Radar.Input.Keyboard.KeyUp(vk);

    public static void MoveMouse(int x, int y) => POE2Radar.Input.Mouse.Move(x, y);

    public static void LeftDown() => POE2Radar.Input.Mouse.LeftDown();

    public static void LeftUp() => POE2Radar.Input.Mouse.LeftUp();

    public static void RightDown() => POE2Radar.Input.Mouse.RightDown();

    public static void RightUp() => POE2Radar.Input.Mouse.RightUp();

    public static void MiddleDown() => POE2Radar.Input.Mouse.MiddleDown();

    public static void MiddleUp() => POE2Radar.Input.Mouse.MiddleUp();
}
