using System.Collections.Concurrent;
using System.Drawing;
using System.Windows.Forms;
using Tenazori;
using Xunit;

public class TraceFileTests
{
    private static string TempFile(string ext) => Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ext);

    [Fact]
    public void バイト列の形式を保って読み書きする()
    {
        byte[] bytes = [0xAC, 0x03, 0x1A, 0x02, 0x02, 0x00, 0xF1, 0x05, 0x00, 0x01];
        string path = TempFile(".tra");
        try
        {
            File.WriteAllBytes(path, bytes);
            Trace trace = TraceFile.Load(path);
            Assert.Equal([new(940, 538, TraceButtons.Right), new(-3840, 5, TraceButtons.Left)], trace.Steps);
            TraceFile.Save(path, trace);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ホイールとキーを新形式で保存し壊れたファイルは拒否する()
    {
        var trace = new Trace([new(1, 2, 0), new(-3, 4, TraceButtons.Middle)],
            [new(0, InputKind.Wheel, 0, -120, 0), new(1, InputKind.KeyDown, 1, 0x25, 0x4B)], 5);
        string path = TempFile(".tenazori");
        try
        {
            TraceFile.Save(path, trace);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal(16 + 2 * 5 + 2 * 10, bytes.Length);
            Trace loaded = TraceFile.Load(path);
            Assert.Equal(trace.Steps, loaded.Steps);
            Assert.Equal(trace.Events, loaded.Events);
            Assert.Equal(5, loaded.IntervalMs);

            // 記録間隔のない旧版の形式
            File.WriteAllBytes(path, [.. "TNZ1"u8, .. bytes[4..12], .. bytes[16..]]);
            Trace old = TraceFile.Load(path);
            Assert.Equal(trace.Events, old.Events);
            Assert.Equal(20, old.IntervalMs);

            File.WriteAllBytes(path, bytes[..^1]);
            Assert.Throws<InvalidDataException>(() => TraceFile.Load(path));
            bytes[26] = 9; // 存在しないステップ番号
            File.WriteAllBytes(path, bytes);
            Assert.Throws<InvalidDataException>(() => TraceFile.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(".tra", 7)]
    [InlineData(".trc", 5)]
    public void 不正なサイズと拡張子を拒否する(string ext, int size)
    {
        string path = TempFile(ext);
        try
        {
            File.WriteAllBytes(path, new byte[size]);
            Assert.Throws<InvalidDataException>(() => TraceFile.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 停止ボタン内の最後のクリックだけを消す()
    {
        TraceStep[] steps = [new(5, 5, TraceButtons.Left), new(5, 5, 0), new(50, 50, TraceButtons.Left), new(50, 50, TraceButtons.Left), new(50, 50, 0)];
        TraceFile.ClearLastPressInside(steps, new Rectangle(100, 100, 10, 10));
        Assert.Equal(3, steps.Count(s => s.Buttons != 0));
        TraceFile.ClearLastPressInside(steps, new Rectangle(40, 40, 20, 20));
        Assert.Equal(TraceButtons.Left, steps[0].Buttons);
        Assert.Equal(1, steps.Count(s => s.Buttons != 0));
    }
}

public class InputCounterTests
{
    [Fact]
    public void 押し続けと長押しの繰り返しは一回と数える()
    {
        const TraceButtons left = TraceButtons.Left, right = TraceButtons.Right;
        TraceStep[] steps = [new(0, 0, left), new(0, 0, left), new(0, 0, left | right), new(0, 0, 0), new(0, 0, left)];
        InputEvent Key(InputKind kind, short key) => new(0, kind, 0, key, 0);
        InputEvent[] events = [Key(InputKind.KeyDown, 65), Key(InputKind.KeyDown, 65), Key(InputKind.KeyUp, 65), Key(InputKind.KeyDown, 65), Key(InputKind.Wheel, 120), Key(InputKind.HorizontalWheel, 120)];
        Assert.Equal(new InputCounts(3, 2, 2), InputCounter.Count(new Trace(steps, events)));
    }
}

public class StopHotkeyTests
{
    private static InputEvent Down(Keys k) => new(0, InputKind.KeyDown, 0, (short)k, 0);
    private static InputEvent Up(Keys k) => new(0, InputKind.KeyUp, 0, (short)k, 0);

    [Fact]
    public void 終了キーだけを除き直前に入力した同じキーは残す()
    {
        InputEvent[] typed = [Down(Keys.LControlKey), Down(Keys.C), Up(Keys.C), Up(Keys.LControlKey), Down(Keys.R), Up(Keys.R)];
        InputEvent[] stop = [Down(Keys.LMenu), Down(Keys.LMenu), Down(Keys.R), Down(Keys.R)];
        Assert.Equal(typed, TraceFile.RemoveStopHotkey([.. typed, .. stop]));
        Assert.Equal(typed, TraceFile.RemoveStopHotkey([.. typed, .. stop, Up(Keys.R), Up(Keys.LMenu)]));
        // Ctrl を押したまま終了しても、利用者が押した Ctrl は残す
        Assert.Equal([Down(Keys.LControlKey)], TraceFile.RemoveStopHotkey([Down(Keys.LControlKey), .. stop]));
        Assert.Empty(TraceFile.RemoveStopHotkey(stop));
        Assert.Empty(TraceFile.RemoveStopHotkey([]));
    }
}

public class AppSettingsTests
{
    [Fact]
    public void 保存した設定を読み戻し不正な値と壊れたファイルは補正する()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(new AppSettings(), AppSettings.Load(path));
            var saved = new AppSettings { RecordInterval = 5, Speed = 2, Loop = true, LoopCount = 7, Countdown = 0, RecordKeyboard = false, ShowDetails = true, RecordName = "受注" };
            saved.Save(path);
            Assert.Equal(saved, AppSettings.Load(path));
            File.WriteAllText(path, """{"RecordInterval":0,"Speed":7,"LoopCount":-1,"Countdown":999}""");
            Assert.Equal(new AppSettings { RecordInterval = 5, LoopCount = 0, Countdown = 30 }, AppSettings.Load(path));
            File.WriteAllText(path, "{壊れた");
            Assert.Equal(new AppSettings(), AppSettings.Load(path));
        }
        finally { File.Delete(path); }
    }
}

public class EngineTests
{
    private sealed class FakeMouse : IInputDevice
    {
        public List<string> Log = [];
        public Point Position => new(-10, 20);
        public TraceButtons ReadButtons() => TraceButtons.Left;
        public void MoveTo(Point p) => Log.Add($"{p.X},{p.Y}");
        public void Press(TraceButtons b) => Log.Add($"+{b}");
        public void Release(TraceButtons b) => Log.Add($"-{b}");
        public void Send(InputEvent e) => Log.Add($"{e.Kind}:{e.Value}");
        public bool IsOnScreen(Point p) => p.X < 100;
    }

    private sealed class Ticks(int count) : ITicker
    {
        public bool WaitNext() => count-- > 0;
    }

    private static (bool Done, string Log) Play(TraceStep[] steps, int start = 0, int loops = 1, int ticks = 1000, Point offset = default, InputEvent[]? events = null)
    {
        var mouse = new FakeMouse();
        bool done = Engine.Play(mouse, new Ticks(ticks), new Trace(steps, events ?? []), start, loops, offset, (_, _) => { });
        return (done, string.Join(" ", mouse.Log));
    }

    private static readonly TraceStep[] Click = [new(1, 1, 0), new(2, 2, TraceButtons.Left), new(3, 3, TraceButtons.Left), new(4, 4, 0)];

    [Fact] public void 記録する()
    {
        var pending = new ConcurrentQueue<InputEvent>([new(0, InputKind.KeyDown, 0, 65, 30)]);
        Trace trace = Engine.Record(new FakeMouse(), new Ticks(2), pending,
            (count, _) => { if (count == 2) pending.Enqueue(new(0, InputKind.KeyUp, 0, 65, 30)); });
        Assert.Equal([new(-10, 20, TraceButtons.Left), new(-10, 20, TraceButtons.Left)], trace.Steps);
        Assert.Equal([new(0, InputKind.KeyDown, 0, 65, 30), new(1, InputKind.KeyUp, 0, 65, 30)], trace.Events);
    }

    private static readonly InputEvent[] KeyEvents =
        [new(0, InputKind.KeyDown, 0, 65, 0), new(1, InputKind.KeyUp, 0, 65, 0), new(2, InputKind.Wheel, 0, 120, 0), new(3, InputKind.KeyDown, 0, 66, 0)];

    [Fact] public void キーとホイールを順に再生し最後に押したままのキーを離す() =>
        Assert.Equal((true, "1,1 KeyDown:65 2,2 +Left KeyUp:65 3,3 Wheel:120 4,4 -Left KeyDown:66 KeyUp:66"), Play(Click, events: KeyEvents));

    [Fact] public void 中断時に押したままのキーを離す() =>
        Assert.Equal((false, "1,1 KeyDown:65 KeyUp:65"), Play(Click, ticks: 1, events: KeyEvents));

    [Fact] public void 途中から始めたら押していないキーは離さない() =>
        Assert.Equal((false, "2,2 +Left -Left"), Play(Click, start: 1, ticks: 1, events: KeyEvents));

    [Fact] public void ドラッグ中は一度だけ押す() =>
        Assert.Equal((true, "1,1 2,2 +Left 3,3 4,4 -Left"), Play(Click));

    [Fact] public void 途中から再生し二回目は先頭に戻る() =>
        Assert.Equal((true, "4,4 1,1 2,2 +Left 3,3 4,4 -Left"), Play(Click, start: 3, loops: 2));

    [Fact] public void 中断時に押したままのボタンを離す() =>
        Assert.Equal((false, "1,1 2,2 +Left -Left"), Play(Click, ticks: 2));

    [Fact] public void ゼロは無限ループ()
    {
        var (done, log) = Play([new(1, 1, 0)], loops: 0, ticks: 50);
        Assert.False(done);
        Assert.Equal(50, log.Split(' ').Length);
    }

    [Fact] public void 画面外は移動もクリックもしない() =>
        Assert.Equal((true, "99,2"), Play([new(2, 2, TraceButtons.Left), new(-1, 2, TraceButtons.Left), new(3, 3, 0)], offset: new(100, 0)));
}
