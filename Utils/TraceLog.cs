using System.Runtime.InteropServices;

namespace POE2Radar.Input;

/// <summary>Flush-on-write trace for the teleport crash. The console closes on a hard exit, so the last line in this file is the last step that finished.</summary>
public static class TraceLog
{
    private static readonly object Gate = new();
    private static readonly string FilePath = System.IO.Path.Combine(AppContext.BaseDirectory, "teleport-debug.log");
    private static UnhandledFilter? _filter;

    public static string Path => FilePath;

    public static void Install()
    {
        Write("---- start pid " + Environment.ProcessId + " ----");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("UNHANDLED " + e.ExceptionObject);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Write("process exit");
        _filter = OnNative;
        SetUnhandledExceptionFilter(_filter);
    }

    public static void Write(string line)
    {
        var text = DateTime.Now.ToString("HH:mm:ss.fff ") + line + Environment.NewLine;
        try
        {
            lock (Gate) File.AppendAllText(FilePath, text);
        }
        catch { /* the log must never take the overlay down */ }
    }

    private static int OnNative(nint info)
    {
        try
        {
            var record = Marshal.ReadIntPtr(info);
            var code = (uint)Marshal.ReadInt32(record);
            var addressAt = IntPtr.Size == 8 ? 16 : 12;
            var addr = Marshal.ReadIntPtr(record, addressAt);
            Write($"NATIVE 0x{code:X8} at 0x{addr:X}");
        }
        catch (Exception ex)
        {
            Write("native filter failed: " + ex.Message);
        }
        return 0; // EXCEPTION_CONTINUE_SEARCH
    }

    private delegate int UnhandledFilter(nint info);

    [DllImport("kernel32.dll")]
    private static extern nint SetUnhandledExceptionFilter(UnhandledFilter filter);
}
