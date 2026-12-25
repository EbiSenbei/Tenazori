using System.Numerics;

namespace Tenazori;

public sealed record InputCounts(int Clicks, int Keys, int Wheels)
{
    public static readonly InputCounts Zero = new(0, 0, 0);

    public override string ToString() => $"クリック {Clicks:N0} 回　キー {Keys:N0} 回　ホイール {Wheels:N0} 回";
}

/// <summary>押した回数を数える。押し続けている間や、長押しによるキーの繰り返しは 1 回とみなす。</summary>
public sealed class InputCounter
{
    private readonly HashSet<short> _heldKeys = [];
    private TraceButtons _heldButtons;

    public InputCounts Counts { get; private set; } = InputCounts.Zero;

    public static InputCounts Count(Trace trace)
    {
        var counter = new InputCounter();
        foreach (TraceStep step in trace.Steps) counter.Add(step);
        foreach (InputEvent action in trace.Events) counter.Add(action);
        return counter.Counts;
    }

    public void Add(TraceStep step)
    {
        int pressed = BitOperations.PopCount((uint)(step.Buttons & ~_heldButtons));
        _heldButtons = step.Buttons;
        if (pressed > 0) Counts = Counts with { Clicks = Counts.Clicks + pressed };
    }

    public void Add(InputEvent action)
    {
        switch (action.Kind)
        {
            case InputKind.KeyDown:
                if (_heldKeys.Add(action.Value)) Counts = Counts with { Keys = Counts.Keys + 1 };
                break;
            case InputKind.KeyUp:
                _heldKeys.Remove(action.Value);
                break;
            default:
                Counts = Counts with { Wheels = Counts.Wheels + 1 };
                break;
        }
    }
}
