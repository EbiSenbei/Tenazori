using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Tenazori;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Input { public uint Type; public InputData Data; }

    /// <summary>自分が再生した入力の目印。利用者の Esc などと区別する。</summary>
    public const nint Marker = 0x544E5A31;


    [DllImport("user32.dll")] public static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeWaitHandle CreateWaitableTimerExW(nint security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint routine, nint arg, bool resume);

    /// <summary>押されているか、前回の確認以降に押されたか。</summary>
    public static bool WasPressed(Keys key) => (GetAsyncKeyState((int)key) & 0x8001) != 0;
}

/// <summary>実際のマウスとキーボード。複数画面(負の座標を含む)に対応する。</summary>
internal sealed class WindowsInput : IInputDevice
{
    private static readonly (TraceButtons Button, Keys Key, uint Down, uint Up)[] Map =
    [
        (TraceButtons.Left, Keys.LButton, 0x0002, 0x0004),
        (TraceButtons.Right, Keys.RButton, 0x0008, 0x0010),
        (TraceButtons.Middle, Keys.MButton, 0x0020, 0x0040),
    ];

    private readonly Rectangle _desktop = SystemInformation.VirtualScreen;
    private readonly Rectangle[] _screens = [.. Screen.AllScreens.Select(s => s.Bounds)];

    public Point Position => Cursor.Position;

    public TraceButtons ReadButtons()
    {
        var result = TraceButtons.None;
        foreach (var m in Map)
            if (Native.WasPressed(m.Key)) result |= m.Button;
        return result;
    }

    public bool IsOnScreen(Point p) => _screens.Any(s => s.Contains(p));

    public void MoveTo(Point p) => Send(
        0x0001 | 0x4000 | 0x8000, // MOVE | VIRTUALDESK | ABSOLUTE
        Normalize(p.X - _desktop.X, _desktop.Width),
        Normalize(p.Y - _desktop.Y, _desktop.Height));

    public void Press(TraceButtons buttons)
    {
        foreach (var m in Map) if (buttons.HasFlag(m.Button)) Send(m.Down);
    }

    public void Release(TraceButtons buttons)
    {
        foreach (var m in Map) if (buttons.HasFlag(m.Button)) Send(m.Up);
    }

    /// <summary>ピクセルの中央を指す 0～65535 の座標にし、丸めによる1ピクセルのずれを防ぐ。</summary>
    private static int Normalize(int value, int size) => (int)((value * 65536L + 32768) / size);

    /// <summary>どのキーにも割り当てられていないキーを 1 回押す。</summary>
    public static void TapUnassignedKey()
    {
        const ushort unassigned = 0xE8;
        foreach (uint flags in new uint[] { 0, 0x2 })
            Send(new Native.Input { Type = 1, Data = new() { Key = new() { Key = unassigned, Flags = flags, Extra = Native.Marker } } });
    }

    public void Send(InputEvent action)
    {
        const uint extended = 0x1, keyUp = 0x2, wheel = 0x0800, horizontalWheel = 0x1000;
        switch (action.Kind)
        {
            case InputKind.Wheel: Send(wheel, data: action.Value); break;
            case InputKind.HorizontalWheel: Send(horizontalWheel, data: action.Value); break;
            default:
                Send(new Native.Input
                {
                    Type = 1,
                    Data = new()
                    {
                        Key = new()
                        {
                            Key = (ushort)action.Value,
                            Scan = action.Scan,
                            Flags = (action.Extended != 0 ? extended : 0) | (action.Kind == InputKind.KeyUp ? keyUp : 0),
                            Extra = Native.Marker,
                        },
                    },
                });
                break;
        }
    }

    private static void Send(uint flags, int x = 0, int y = 0, int data = 0) => Send(new Native.Input
    {
        Data = new() { Mouse = new() { Dx = x, Dy = y, Data = unchecked((uint)data), Flags = flags, Extra = Native.Marker } },
    });

    private static void Send(Native.Input input) => Native.SendInput(1, [input], Marshal.SizeOf<Native.Input>());
}

/// <summary>
/// 高精度タイマー。最小化中も精度が落ちないよう timeBeginPeriod ではなく高分解能の待機タイマーを使う。
/// </summary>
internal sealed class HighResolutionTicker : ITicker, IDisposable
{
    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle()
        {
            const uint highResolution = 0x2, allAccess = 0x1F0003;
            SafeWaitHandle = Native.CreateWaitableTimerExW(0, null, highResolution, allAccess);
            if (SafeWaitHandle.IsInvalid) throw new Win32Exception();
        }
    }

    private readonly TimerHandle _timer = new();
    private readonly WaitHandle[] _handles;
    private readonly long _interval;
    private long _next = Stopwatch.GetTimestamp();

    public HighResolutionTicker(double milliseconds, WaitHandle stop)
    {
        _interval = (long)(milliseconds * Stopwatch.Frequency / 1000);
        _handles = [stop, _timer];
    }

    public bool WaitNext()
    {
        _next += _interval;
        long remaining = _next - Stopwatch.GetTimestamp();
        // スリープ復帰などで大きく遅れたときは、まとめて実行せず現在時刻から再開する
        if (remaining < -Stopwatch.Frequency / 4) _next = Stopwatch.GetTimestamp();
        if (remaining > 0)
        {
            long due = -Math.Max(1, remaining * 10_000_000 / Stopwatch.Frequency); // 100ns 単位の相対時刻
            if (!Native.SetWaitableTimer(_timer.SafeWaitHandle, in due, 0, 0, 0, false)) throw new Win32Exception();
            if (WaitHandle.WaitAny(_handles) == 0) return false;
        }
        else if (_handles[0].WaitOne(0)) return false;
        return true;
    }

    public void Dispose() => _timer.Dispose();
}
