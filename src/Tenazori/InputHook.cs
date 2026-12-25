using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Tenazori;

/// <summary>
/// 入力を監視し、ショートカットと停止キーの検出、ホイール・キー操作の取得を行う。
/// RegisterHotKey は、登録に成功してもほかの常駐ソフトの影響で通知が届かないことがあるため使わない。
/// 専用スレッドで動かし、画面の処理が重くても Windows にフックを外されないようにする。
/// </summary>
internal sealed class InputHook : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo { public uint Key, Scan, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInfo { public int X, Y; public uint Data, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; public uint Private; }

    private delegate nint HookProc(int code, nint message, nint data);

    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint id, nint w, nint l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);

    private const int KeyboardHook = 13, MouseHook = 14;
    private const uint Quit = 0x12;

    private readonly Keys? _stopKey;
    private readonly EventWaitHandle? _stop;
    private readonly bool _recordKeyboard;
    private readonly Action<InputEvent>? _onInput;
    private readonly Func<Keys, bool>? _onHotkey;
    private readonly HashSet<uint> _swallowed = [];
    private readonly HashSet<uint> _heldAtStart = [];
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private Exception? _error;

    /// <param name="onInput">null ならキーだけを監視する。</param>
    /// <param name="onHotkey">Alt とともに押されたキーを受け取り、処理したら true を返す。監視スレッドで呼ばれる。</param>
    public InputHook(Keys? stopKey, EventWaitHandle? stop, bool recordKeyboard = false,
        Action<InputEvent>? onInput = null, Func<Keys, bool>? onHotkey = null)
    {
        (_stopKey, _stop, _recordKeyboard, _onInput, _onHotkey) = (stopKey, stop, recordKeyboard, onInput, onHotkey);
        // 開始時に押されていたキーは離されるまで記録しない
        for (uint key = 1; key < 255; key++)
            if (Native.GetAsyncKeyState((int)key) < 0) _heldAtStart.Add(key);
        _thread = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
        _ready.Wait();
        if (_error is not null) throw _error;
    }

    private void Listen()
    {
        HookProc onKey = OnKey, onMouse = OnMouse;
        nint keyboard = 0, mouse = 0;
        try
        {
            _threadId = GetCurrentThreadId();
            PeekMessageW(out _, 0, 0, 0, 0); // 終了通知を受け取れるよう、メッセージキューを先に作る
            nint module = GetModuleHandleW(null);
            if (_stopKey is not null || _recordKeyboard || _onHotkey is not null)
            {
                keyboard = SetWindowsHookExW(KeyboardHook, onKey, module, 0);
                if (keyboard == 0) throw new Win32Exception();
            }
            if (_onInput is not null)
            {
                mouse = SetWindowsHookExW(MouseHook, onMouse, module, 0);
                if (mouse == 0) throw new Win32Exception();
            }
            _ready.Set();
            while (GetMessageW(out _, 0, 0, 0) > 0) { }
        }
        catch (Exception ex) { _error = ex; }
        finally
        {
            if (keyboard != 0) UnhookWindowsHookEx(keyboard);
            if (mouse != 0) UnhookWindowsHookEx(mouse);
            _ready.Set();
            GC.KeepAlive(onKey);
            GC.KeepAlive(onMouse);
        }
    }

    private nint OnKey(int code, nint message, nint data)
    {
        if (code == 0)
        {
            var info = Marshal.PtrToStructure<KeyInfo>(data);
            bool up = (info.Flags & 0x80) != 0;
            if (info.Extra != Native.Marker)
            {
                if (_stopKey is { } key && info.Key == (uint)key)
                {
                    if (!up) _stop?.Set();
                    return 1; // 停止の操作は、使用中のアプリに渡さない
                }
                if (_onHotkey is not null)
                {
                    // 処理したキーは、長押しの繰り返しと離す操作も含めて、使用中のアプリに渡さない
                    if (_swallowed.Contains(info.Key))
                    {
                        if (up) _swallowed.Remove(info.Key);
                        return 1;
                    }
                    if (!up && IsAltOnly() && _onHotkey((Keys)info.Key))
                    {
                        // 使用中のアプリには Alt だけが届き、離したときにメニューが選ばれてしまうため、間に空のキーをはさむ
                        WindowsInput.TapUnassignedKey();
                        _swallowed.Add(info.Key);
                        return 1;
                    }
                }
                bool ignored = up ? _heldAtStart.Remove(info.Key) : _heldAtStart.Contains(info.Key);
                if (_recordKeyboard && !ignored && info.Key != (uint)Keys.Packet)
                    _onInput?.Invoke(new(0, up ? InputKind.KeyUp : InputKind.KeyDown,
                        (byte)(info.Flags & 1), (short)info.Key, (ushort)info.Scan));
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private static bool IsAltOnly()
    {
        static bool Down(Keys key) => Native.GetAsyncKeyState((int)key) < 0;
        return Down(Keys.Menu) && !Down(Keys.ControlKey) && !Down(Keys.ShiftKey) && !Down(Keys.LWin) && !Down(Keys.RWin);
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        const int wheel = 0x20A, horizontalWheel = 0x20E;
        if (code == 0 && message is (wheel or horizontalWheel))
        {
            var info = Marshal.PtrToStructure<MouseInfo>(data);
            _onInput?.Invoke(new(0, message == wheel ? InputKind.Wheel : InputKind.HorizontalWheel, 0, (short)(info.Data >> 16), 0));
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        PostThreadMessageW(_threadId, Quit, 0, 0);
        _thread.Join();
        _ready.Dispose();
    }
}
