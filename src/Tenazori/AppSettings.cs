using System.Text.Json;

namespace Tenazori;

/// <summary>次回起動時に引き継ぐ設定。位置のずらし量は、誤った場所のクリックを防ぐため引き継がない。</summary>
public sealed record AppSettings
{
    public const int DefaultInterval = 20, MaxInterval = 200, MaxLoops = 32767, MaxCountdown = 30;
    public static readonly double[] Speeds = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 5, 10];

    /// <summary>画面で選べる記録間隔(ms)。</summary>
    public static readonly int[] Intervals = [5, 10, 20, 50];

    public int RecordInterval { get; init; } = DefaultInterval;
    public double Speed { get; init; } = 1;
    /// <summary>1 回だけ再生するなら false。</summary>
    public bool Loop { get; init; }
    /// <summary>0 は止めるまで続ける。</summary>
    public int LoopCount { get; init; } = 1;
    public int Countdown { get; init; } = 3;
    public bool Minimize { get; init; }
    public bool TopMost { get; init; }
    public bool RecordKeyboard { get; init; } = true;
    public bool ShowDetails { get; init; }
    /// <summary>自動保存した記録の名前。名前を付けて保存していなければ null。</summary>
    public string? RecordName { get; init; }

    /// <summary>ファイルがない、または壊れているときは初期値を返す。</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new();
            AppSettings s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new();
            return s with
            {
                RecordInterval = Intervals.MinBy(i => Math.Abs((long)i - s.RecordInterval)),
                Speed = Speeds.Contains(s.Speed) ? s.Speed : 1,
                LoopCount = Math.Clamp(s.LoopCount, 0, MaxLoops),
                Countdown = Math.Clamp(s.Countdown, 0, MaxCountdown),
            };
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
}
