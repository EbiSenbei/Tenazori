using System.Runtime.InteropServices;

namespace Tenazori;

[Flags]
public enum TraceButtons : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 4, // サンプルに中クリックがなく、4 は推定値
}

/// <summary>.tra の1ステップ。X(int16), Y(int16), ボタン(byte) の5バイト。</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct TraceStep(short X, short Y, TraceButtons Buttons)
{
    public const int Size = 5;
}

public enum InputKind : byte { Wheel, HorizontalWheel, KeyDown, KeyUp }

/// <summary>ホイールまたはキーの操作。Step 番目のステップの直後に再生する。</summary>
/// <param name="Value">ホイールの回転量、または仮想キーコード。</param>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct InputEvent(int Step, InputKind Kind, byte Extended, short Value, ushort Scan)
{
    public const int Size = 10;
}

/// <param name="IntervalMs">記録間隔。間隔を持たない形式では、元アプリの初期値 20 ms とみなす。</param>
public sealed record Trace(TraceStep[] Steps, InputEvent[] Events, int IntervalMs = AppSettings.DefaultInterval)
{
    public static readonly Trace Empty = new([], []);
}

/// <summary>
/// .tra: ステップだけの互換形式。
/// .tenazori: "TNZ2", ステップ数(int32), 操作数(int32), 記録間隔ms(int32), ステップ列, 操作列。
/// 旧版の "TNZ1" には記録間隔がない。
/// </summary>
public static class TraceFile
{
    public const string Extension = ".tenazori", LegacyExtension = ".tra";
    private static ReadOnlySpan<byte> Magic => "TNZ2"u8;
    private static ReadOnlySpan<byte> MagicV1 => "TNZ1"u8;

    public static bool IsLegacy(string path) =>
        Path.GetExtension(path).Equals(LegacyExtension, StringComparison.OrdinalIgnoreCase);

    public static Trace Load(string path)
    {
        if (IsLegacy(path))
        {
            byte[] legacy = File.ReadAllBytes(path);
            if (legacy.Length % TraceStep.Size != 0)
                throw new InvalidDataException("ファイルサイズが軌跡ログの形式と一致しません。");
            return new(MemoryMarshal.Cast<byte, TraceStep>(legacy).ToArray(), []);
        }
        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("対応しているのは .tenazori と .tra ファイルだけです。");

        ReadOnlySpan<byte> bytes = File.ReadAllBytes(path);
        bool v1 = bytes.StartsWith(MagicV1);
        int headerSize = v1 ? 12 : 16;
        if (bytes.Length < headerSize || !(v1 || bytes.StartsWith(Magic)))
            throw new InvalidDataException("Tenazori の記録ファイルではありません。");
        int stepCount = BitConverter.ToInt32(bytes[4..]), eventCount = BitConverter.ToInt32(bytes[8..]);
        int interval = v1 ? AppSettings.DefaultInterval : BitConverter.ToInt32(bytes[12..]);
        long stepBytes = (long)stepCount * TraceStep.Size;
        if (stepCount < 0 || eventCount < 0 || interval is < 1 or > AppSettings.MaxInterval ||
            bytes.Length != headerSize + stepBytes + (long)eventCount * InputEvent.Size)
            throw new InvalidDataException("記録ファイルが壊れています（サイズや記録間隔が不正です）。");

        var body = bytes[headerSize..];
        var trace = new Trace(
            MemoryMarshal.Cast<byte, TraceStep>(body[..(int)stepBytes]).ToArray(),
            MemoryMarshal.Cast<byte, InputEvent>(body[(int)stepBytes..]).ToArray(),
            interval);
        int previous = 0;
        foreach (InputEvent e in trace.Events)
        {
            if (e.Step < previous || e.Step >= stepCount || !Enum.IsDefined(e.Kind))
                throw new InvalidDataException("記録ファイルが壊れています（操作の内容が不正です）。");
            previous = e.Step;
        }
        return trace;
    }

    /// <summary>書き込み途中の失敗で既存ファイルを壊さないよう、一時ファイル経由で置き換える。</summary>
    public static void Save(string path, Trace trace)
    {
        string temp = path + ".tmp";
        using (var file = File.Create(temp))
        {
            if (!IsLegacy(path))
            {
                file.Write(Magic);
                file.Write(BitConverter.GetBytes(trace.Steps.Length));
                file.Write(BitConverter.GetBytes(trace.Events.Length));
                file.Write(BitConverter.GetBytes(trace.IntervalMs));
            }
            file.Write(MemoryMarshal.AsBytes<TraceStep>(trace.Steps));
            if (!IsLegacy(path)) file.Write(MemoryMarshal.AsBytes<InputEvent>(trace.Events));
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>記録の終了に使った Alt+R を末尾から取り除く。それより前に入力した同じキーは残す。</summary>
    public static InputEvent[] RemoveStopHotkey(InputEvent[] events)
    {
        static bool IsAlt(InputEvent e) => (Keys)e.Value is Keys.LMenu or Keys.RMenu or Keys.Menu;

        int i = events.Length - 1;
        // 終了が間に合わず、キーを離すところまで記録されている場合がある
        while (i >= 0 && events[i].Kind == InputKind.KeyUp && (IsAlt(events[i]) || events[i].Value == (short)Keys.R)) i--;
        if (i < 0 || events[i].Kind != InputKind.KeyDown || events[i].Value != (short)Keys.R) return events;
        while (i >= 0 && events[i].Kind == InputKind.KeyDown && events[i].Value == (short)Keys.R) i--; // 長押しの繰り返しを含む
        while (i >= 0 && events[i].Kind == InputKind.KeyDown && IsAlt(events[i])) i--;
        return events[..(i + 1)];
    }

    /// <summary>末尾の一続きのクリックが area 内なら、そのボタン状態を消す(停止ボタンのクリック対策)。</summary>
    public static void ClearLastPressInside(TraceStep[] steps, Rectangle area)
    {
        int i = steps.Length - 1;
        while (i >= 0 && steps[i].Buttons == TraceButtons.None) i--;
        for (; i >= 0 && steps[i].Buttons != TraceButtons.None && area.Contains(steps[i].X, steps[i].Y); i--)
            steps[i] = steps[i] with { Buttons = TraceButtons.None };
    }
}
