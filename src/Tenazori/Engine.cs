using System.Collections.Concurrent;

namespace Tenazori;

public interface IInputDevice
{
    Point Position { get; }
    /// <summary>現在押されているか、前回の呼び出し以降に押されたボタン。</summary>
    TraceButtons ReadButtons();
    /// <summary>移動し、その位置で change のボタンを押す(down)または離す。</summary>
    void MoveTo(Point position);
    void Press(TraceButtons buttons);
    void Release(TraceButtons buttons);
    bool IsOnScreen(Point position);
    void Send(InputEvent action);
}

public interface ITicker
{
    /// <summary>次の周期まで待つ。停止要求があれば false。</summary>
    bool WaitNext();
}

public static class Engine
{
    /// <param name="pending">ホイールとキーの操作が別スレッドから届くキュー。Step は記録時に付ける。</param>
    public static Trace Record(IInputDevice input, ITicker ticker, ConcurrentQueue<InputEvent> pending, Action<int, InputCounts> onStep)
    {
        var steps = new List<TraceStep>();
        var events = new List<InputEvent>();
        var counter = new InputCounter();
        input.ReadButtons(); // 開始前のクリック履歴を捨てる
        while (ticker.WaitNext())
        {
            Point p = input.Position;
            steps.Add(new TraceStep(ToShort(p.X), ToShort(p.Y), input.ReadButtons()));
            counter.Add(steps[^1]);
            Drain();
            onStep(steps.Count, counter.Counts);
        }
        if (steps.Count > 0) Drain(); // 最後の周期のあとに届いた操作
        return new([.. steps], [.. events]);

        void Drain()
        {
            while (pending.TryDequeue(out InputEvent action))
            {
                events.Add(action with { Step = steps.Count - 1 });
                counter.Add(action);
            }
        }
    }

    /// <param name="loops">再生回数。0 は無限。</param>
    /// <returns>最後まで再生したら true、中断されたら false。</returns>
    public static bool Play(IInputDevice input, ITicker ticker, Trace trace, int start, int loops,
        Point offset, Action<int, int> onStep)
    {
        TraceStep[] steps = trace.Steps;
        if (steps.Length == 0) return true;
        for (int loop = 1; loops == 0 || loop <= loops; loop++)
        {
            var held = TraceButtons.None;
            var previous = TraceButtons.None;
            var keys = new Dictionary<short, InputEvent>();
            int next = 0;
            try
            {
                for (int i = loop == 1 ? start : 0; i < steps.Length; i++)
                {
                    if (!ticker.WaitNext()) return false;
                    while (next < trace.Events.Length && trace.Events[next].Step < i) next++; // 途中から始めた場合
                    TraceStep s = steps[i];
                    var p = new Point(s.X + offset.X, s.Y + offset.Y);
                    bool visible = input.IsOnScreen(p);
                    if (visible) input.MoveTo(p);

                    TraceButtons up = held & ~s.Buttons;
                    if (up != 0) { input.Release(up); held &= ~up; }

                    // 画面外で押されたクリックは、途中で画面内に戻っても再現しない
                    TraceButtons down = s.Buttons & ~previous;
                    if (visible && down != 0) { held |= down; input.Press(down); }
                    previous = s.Buttons;

                    for (; next < trace.Events.Length && trace.Events[next].Step == i; next++)
                    {
                        InputEvent action = trace.Events[next];
                        bool send = action.Kind switch
                        {
                            InputKind.KeyDown => true,
                            InputKind.KeyUp => keys.Remove(action.Value), // 押していないキーは離さない
                            _ => visible,
                        };
                        if (action.Kind == InputKind.KeyDown) keys[action.Value] = action;
                        if (send) input.Send(action);
                    }
                    onStep(i, loop);
                }
            }
            finally
            {
                if (held != 0) input.Release(held);
                foreach (InputEvent key in keys.Values) input.Send(key with { Kind = InputKind.KeyUp });
            }
        }
        return true;
    }

    private static short ToShort(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
