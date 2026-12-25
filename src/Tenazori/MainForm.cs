using System.Collections.Concurrent;
using System.ComponentModel;

namespace Tenazori;

internal sealed partial class MainForm : Form
{
    private const string AppTitle = "Tenazori（テナゾリ）";

    private enum Mode { Idle, Recording, Playing }

    /// <param name="Name">保存先のファイル名。まだ保存していなければ null。</param>
    private sealed record Document(Trace Trace, string? Name)
    {
        public static readonly Document Empty = new(Trace.Empty, null);
        public InputCounts Counts { get; } = InputCounter.Count(Trace);
        public bool IsEmpty => Trace.Steps.Length == 0;
    }

    private readonly string _defaultPath = Path.Combine(AppContext.BaseDirectory, "default.tenazori");
    private readonly string _legacyDefaultPath = Path.Combine(AppContext.BaseDirectory, "default.tra");
    private readonly string _settingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private readonly string? _startupFile, _restoredName;

    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 50 };

    private Document _document = Document.Empty, _previous = Document.Empty;
    private bool _changed, _detailsOpen;
    private InputHook? _hotkeys;
    private Mode _mode;
    private ManualResetEvent? _stopSignal;
    private Task _work = Task.CompletedTask;
    private bool _stoppedByMouse, _stoppedByHotkey;

    // 作業スレッドが書き、画面更新タイマーが読む
    private volatile int _liveStep, _liveLoop;
    private volatile InputCounts _liveInput = InputCounts.Zero;
    /// <summary>開始までの残り秒数。0 は開始済み、負は修飾キーが離されるのを待っている。</summary>
    private volatile int _liveCountdown;
    private double _playInterval;
    private int _playLoops;

    public MainForm(string? startupFile)
    {
        _startupFile = startupFile;
        Text = AppTitle;
        using (Stream icon = typeof(MainForm).Assembly.GetManifestResourceStream("tenazori.ico")!) Icon = new Icon(icon);
        _escHint = MakeEscHint();
        BuildLayout();

        Size desktop = SystemInformation.VirtualScreen.Size;
        (_offsetX.Minimum, _offsetX.Maximum) = (-desktop.Width / 2, desktop.Width / 2);
        (_offsetY.Minimum, _offsetY.Maximum) = (-desktop.Height / 2, desktop.Height / 2);
        _speed.Items.AddRange([.. AppSettings.Speeds.Select(s => (object)$"{s:0.##} 倍")]);
        string[] fineness = ["とても細かい", "細かい", "標準", "粗い"];
        _interval.Items.AddRange([.. AppSettings.Intervals.Zip(fineness, (ms, name) => (object)$"{name}（1 秒に {1000 / ms} 回）")]);

        _rec.Click += (_, _) => StartRecording();
        _stop.Click += (_, e) => { _stoppedByMouse = e is MouseEventArgs; _stopSignal?.Set(); };
        _play.Click += (_, _) => StartPlaying();
        _save.Click += (_, _) => SaveAs();
        _undo.Click += (_, _) => RestorePrevious();
        _load.Click += (_, _) => OpenFile();
        _topMost.CheckedChanged += (_, _) => TopMost = _topMost.Checked;
        _forever.CheckedChanged += (_, _) => _repeat.Enabled = !_forever.Checked;
        _detailsToggle.Click += (_, _) => ShowDetails(!_detailsOpen);
        _offsetX.ValueChanged += (_, _) => UpdateNormalPage();
        _offsetY.ValueChanged += (_, _) => UpdateNormalPage();
        _progress.ValueChanged += (_, _) => { if (_mode == Mode.Idle) UpdateNormalPage(); };
        // マウスでつまみを動かす間はカーソルを奪わない。位置の確認はキーボード操作のときだけ行う
        _progress.KeyboardMoved += PreviewPosition;
        _refresh.Tick += (_, _) => UpdateLivePage();
        AppSettings settings = AppSettings.Load(_settingsPath);
        ApplySettings(settings);
        _restoredName = settings.RecordName;
        ApplyMode(Mode.Idle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_startupFile is not null)
        {
            // 作業フォルダーになければ、アプリと同じフォルダーを探す
            string path = Path.GetFullPath(_startupFile);
            if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, _startupFile);
            if (LoadFrom(path)) StartPlaying();
        }
        else
        {
            string path = File.Exists(_defaultPath) ? _defaultPath : _legacyDefaultPath;
            if (File.Exists(path) && LoadFrom(path))
            {
                _document = _document with { Name = _restoredName };
                _changed = false;
                _message.Text = "前回の記録を開きました";
                UpdateNormalPage();
            }
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            _hotkeys = new InputHook(null, null, onHotkey: key =>
            {
                if (key is not (Keys.R or Keys.P)) return false;
                BeginInvoke(() => OnHotkey(key));
                return true;
            });
        }
        catch (Win32Exception ex)
        {
            _hotkeyWarning.Text = $"※ ショートカットキーを使えません。ボタンで操作してください。（{ex.Message}）";
            _hotkeyWarning.Visible = true;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _hotkeys?.Dispose();
        base.OnFormClosed(e);
    }

    private void OnHotkey(Keys key)
    {
        if (key == Keys.R && _mode == Mode.Recording)
        {
            _stoppedByHotkey = true;
            _stopSignal?.Set();
        }
        // ファイル選択やメッセージの表示中(この画面が無効な間)は始めない
        else if (_mode == Mode.Idle && CanFocus)
        {
            if (key == Keys.R) StartRecording();
            else if (key == Keys.P) StartPlaying();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_mode != Mode.Idle)
        {
            // 記録結果の受け取りとボタンの解放が済んでから閉じる
            e.Cancel = true;
            _stopSignal?.Set();
            _work.ContinueWith(_ => BeginInvoke(Close), TaskScheduler.Default);
        }
        else
        {
            // 設定を保存できなくても、終了は妨げない
            try { CurrentSettings().Save(_settingsPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (!e.Cancel && _changed)
        {
            try { TraceFile.Save(_defaultPath, _document.Trace); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                e.Cancel = MessageBox.Show(this, $"軌跡を default.tenazori に保存できませんでした。\n{ex.Message}\n\n保存せずに終了しますか？",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes;
            }
        }
        base.OnFormClosing(e);
    }

    private void StartRecording()
    {
        int interval = AppSettings.Intervals[_interval.SelectedIndex];
        bool keyboard = _keyboard.Checked;
        _stoppedByMouse = _stoppedByHotkey = false;
        Trace recorded = Trace.Empty;
        var pending = new ConcurrentQueue<InputEvent>();
        Run(Mode.Recording, interval,
            stop => new InputHook(null, stop, keyboard, pending.Enqueue),
            ticker => recorded = Engine.Record(new WindowsInput(), ticker, pending, (count, input) => { _liveInput = input; _liveStep = count; }),
            () =>
            {
                if (_stoppedByMouse)
                    TraceFile.ClearLastPressInside(recorded.Steps, _stop.RectangleToScreen(_stop.ClientRectangle));
                recorded = recorded with
                {
                    IntervalMs = interval,
                    Events = _stoppedByHotkey ? TraceFile.RemoveStopHotkey(recorded.Events) : recorded.Events,
                };
                SetDocument(new(recorded, null));
                _changed = true;
                _message.Text = "記録しました";
            });
    }

    private void StartPlaying()
    {
        if (_mode != Mode.Idle || _document.IsEmpty) return;
        Trace trace = _document.Trace;
        int start = _progress.Value, loops = _forever.Checked ? 0 : (int)_repeat.Value;
        var offset = new Point((int)_offsetX.Value, (int)_offsetY.Value);
        _playInterval = trace.IntervalMs / AppSettings.Speeds[_speed.SelectedIndex];
        _playLoops = loops;
        bool finished = false;
        Run(Mode.Playing, _playInterval,
            stop => new InputHook(Keys.Escape, stop),
            ticker => finished = Engine.Play(new WindowsInput(), ticker, trace, start, loops, offset,
                (index, loop) => { _liveStep = index; _liveLoop = loop; }),
            () =>
            {
                // 中断時は、その位置から再開できるように残す
                _progress.Value = finished ? 0 : Math.Min(_liveStep, _progress.Maximum);
                _message.Text = finished ? "再生が終わりました" : "中断しました（再生で続きから）";
            });
    }

    private void Run(Mode mode, double interval, Func<ManualResetEvent, InputHook> createHook, Action<ITicker> work, Action completed)
    {
        if (_mode != Mode.Idle) return;
        _liveStep = mode == Mode.Playing ? _progress.Value : 0;
        _liveLoop = 1;
        _liveInput = InputCounts.Zero;
        _message.Text = "";
        int countdown = _liveCountdown = (int)_countdown.Value;
        var stop = _stopSignal = new ManualResetEvent(false);
        ApplyMode(mode);
        bool minimized = false;
        _work = RunAsync();

        async Task RunAsync()
        {
            try
            {
                if (!await Task.Run(() => CountDown(countdown, stop)))
                {
                    _message.Text = "開始を取り消しました";
                    return;
                }
                UpdateLivePage(); // 再生したクリックで押されないよう、先に取り消しボタンを消す
                minimized = _minimize.Checked;
                if (minimized) WindowState = FormWindowState.Minimized;
                await Task.Factory.StartNew(() =>
                {
                    Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
                    using InputHook hook = createHook(stop);
                    using var ticker = new HighResolutionTicker(interval, stop);
                    work(ticker);
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                completed();
            }
            catch (Exception ex)
            {
                _message.Text = "エラーで停止しました";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _stopSignal = null;
                stop.Dispose();
                ApplyMode(Mode.Idle);
                if (minimized && WindowState == FormWindowState.Minimized)
                {
                    WindowState = FormWindowState.Normal;
                    Activate();
                }
            }
        }
    }

    /// <summary>開始まで待つ。Esc か停止ボタンで取り消されたら false。</summary>
    private bool CountDown(int seconds, ManualResetEvent stop)
    {
        using var hook = new InputHook(Keys.Escape, stop);
        try
        {
            for (_liveCountdown = seconds; _liveCountdown > 0; _liveCountdown--)
                if (stop.WaitOne(1000)) return false;
            // 開始に使った Ctrl や Alt が押されたままだと、再生するクリックやキーの意味が変わる
            while (new[] { Keys.ControlKey, Keys.Menu, Keys.ShiftKey, Keys.LWin, Keys.RWin }.Any(k => Native.GetAsyncKeyState((int)k) < 0))
            {
                _liveCountdown = -1;
                if (stop.WaitOne(10)) return false;
            }
            return !stop.WaitOne(0);
        }
        finally { _liveCountdown = 0; }
    }

    private void ApplyMode(Mode mode)
    {
        _mode = mode;
        bool idle = mode == Mode.Idle;
        SuspendLayout();
        if (idle) UpdateNormalPage(); else UpdateLivePage();
        // 先に隠してから出し、2 つの画面が同時に見えて窓が伸びるのを防ぐ
        (idle ? _livePage : _normalPage).Visible = false;
        (idle ? _normalPage : _livePage).Visible = true;
        ResumeLayout();
        _refresh.Enabled = !idle;
        (idle ? _rec : _stop).Focus();
    }

    private void ShowDetails(bool open)
    {
        _details.Visible = _detailsOpen = open;
        UpdateNormalPage();
    }

    private void UpdateNormalPage()
    {
        Text = AppTitle;
        Trace trace = _document.Trace;
        bool any = !_document.IsEmpty;
        double seconds = trace.Steps.Length * trace.IntervalMs / 1000.0;
        _name.Text = _document.Name ?? (any ? "名前のない記録" : "");
        _badge.Visible = any && _document.Name is null;
        _length.Text = !any ? "記録なし" : seconds < 60 ? $"{Math.Floor(seconds * 10 + 1e-6) / 10:0.0}" : FormatTime(seconds);
        _lengthUnit.Text = !any ? "" : seconds < 60 ? "秒の記録" : "の記録";
        _counts.Text = any ? _document.Counts.ToString() : "記録ボタンか Alt + R で始めます";
        _position.Text = FormatTime(_progress.Value * trace.IntervalMs / 1000.0);
        _total.Text = FormatTime(seconds);
        _play.Enabled = _save.Enabled = _progress.Enabled = any;
        _undo.Enabled = !_previous.IsEmpty;
        // 閉じていても、クリック位置が変わる設定に気付けるようにする
        bool shifted = _offsetX.Value != 0 || _offsetY.Value != 0;
        _detailsToggle.Text = $"{(_detailsOpen ? "▾" : "▸")} 詳細設定{(shifted ? "（位置を調整中）" : "")}";
    }

    private void UpdateLivePage()
    {
        int step = _liveStep, countdown = _liveCountdown;
        bool recording = _mode == Mode.Recording, waiting = countdown != 0;
        string action = recording ? "記録" : "再生";

        _band.BackColor = waiting ? Palette.Wait : recording ? Palette.Record : Palette.Play;
        _round.Visible = _liveProgress.Visible = _clockTotal.Visible = !waiting && !recording;
        _liveCounts.Visible = waiting || recording;
        // 再生中は、再生したクリックで止まらないよう、ボタンを置かない
        _stop.Visible = waiting || recording;
        _escHint.Visible = !waiting && !recording;
        _liveNote.Visible = recording && _keyboard.Checked;
        if (waiting)
        {
            _state.Text = $"まもなく{action}します";
            _clock.Text = countdown > 0 ? countdown.ToString() : "…";
            _liveCounts.Text = countdown > 0 ? $"{action}する画面に切り替えてください" : "Ctrl・Alt・Shift・Windows キーを離すと始まります";
            SetStopButton("取り消す", "Esc", Palette.Text);
            _liveNote.Text = "キーボードの入力も記録します。";
            Text = countdown > 0 ? $"{countdown} 秒後に{action} - Tenazori" : AppTitle;
            return;
        }
        Text = $"{action}中 - Tenazori";
        if (recording)
        {
            _state.Text = "● 記録中";
            _clock.Text = FormatTime(step * AppSettings.Intervals[_interval.SelectedIndex] / 1000.0);
            _liveCounts.Text = _liveInput.ToString();
            SetStopButton("■ 記録を終了", "Alt + R", Palette.Record);
            _liveNote.Text = "キーボードの入力も記録しています。";
        }
        else
        {
            int length = _document.Trace.Steps.Length;
            _state.Text = "▶ 再生中";
            _round.Text = _playLoops == 0 ? $"{_liveLoop:N0} 回目" : $"{_liveLoop:N0} 回目 / {_playLoops:N0} 回";
            _clock.Text = FormatTime(step * _playInterval / 1000);
            _clockTotal.Text = $"/ {FormatTime(length * _playInterval / 1000)}";
            _liveProgress.Ratio = (step + 1.0) / length;
        }
    }

    private void SetStopButton(string text, string shortcut, Color accent)
    {
        if (_stop.Text == text) return;
        (_stop.Text, _stop.Shortcut, _stop.Accent) = (text, shortcut, accent);
        _stop.Invalidate();
    }

    private static string FormatTime(double seconds)
    {
        // 59.96 秒が 0:60.0 にならないよう、先に 0.1 秒単位へそろえる
        long tenths = (long)(seconds * 10 + 1e-6);
        return tenths < 36000
            ? $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}"
            : $"{tenths / 36000}:{tenths / 600 % 60:00}:{tenths / 10 % 60:00}";
    }

    private AppSettings CurrentSettings() => new()
    {
        RecordInterval = AppSettings.Intervals[_interval.SelectedIndex],
        Speed = AppSettings.Speeds[_speed.SelectedIndex],
        Loop = _forever.Checked || _repeat.Value > 1,
        LoopCount = _forever.Checked ? 0 : (int)_repeat.Value,
        Countdown = (int)_countdown.Value,
        Minimize = _minimize.Checked,
        TopMost = _topMost.Checked,
        RecordKeyboard = _keyboard.Checked,
        ShowDetails = _detailsOpen,
        RecordName = _document.Name,
    };

    private void ApplySettings(AppSettings s)
    {
        _interval.SelectedIndex = Array.IndexOf(AppSettings.Intervals, s.RecordInterval);
        _speed.SelectedIndex = Array.IndexOf(AppSettings.Speeds, s.Speed);
        _forever.Checked = s.Loop && s.LoopCount == 0;
        _repeat.Value = s.Loop ? Math.Max(1, s.LoopCount) : 1;
        _countdown.Value = s.Countdown;
        _minimize.Checked = s.Minimize;
        _topMost.Checked = s.TopMost;
        _keyboard.Checked = s.RecordKeyboard;
        ShowDetails(s.ShowDetails);
    }

    /// <summary>今の記録と1つ前の記録を入れ替える。もう一度押すと元に戻る。</summary>
    private void RestorePrevious()
    {
        SetDocument(_previous);
        _changed = true;
        _message.Text = "記録を入れ替えました";
    }

    private void SetDocument(Document document)
    {
        if (!_document.IsEmpty) _previous = _document;
        _document = document;
        _progress.Value = 0;
        _progress.Maximum = Math.Max(0, document.Trace.Steps.Length - 1);
        if (_mode == Mode.Idle) UpdateNormalPage();
    }

    private void PreviewPosition()
    {
        if (_mode != Mode.Idle || _document.IsEmpty) return;
        TraceStep s = _document.Trace.Steps[_progress.Value];
        var p = new Point(s.X + (int)_offsetX.Value, s.Y + (int)_offsetY.Value);
        var mouse = new WindowsInput();
        if (mouse.IsOnScreen(p)) mouse.MoveTo(p);
        _message.Text = "この時点の位置に動かしました";
    }

    private bool LoadFrom(string path)
    {
        try
        {
            SetDocument(new(TraceFile.Load(path), Path.GetFileNameWithoutExtension(path)));
            _changed = true;
            _message.Text = "開きました";
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"{path}\n\n{ex.Message}", "開けませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void OpenFile()
    {
        using var dialog = new OpenFileDialog { Filter = "記録ファイル (*.tenazori;*.tra)|*.tenazori;*.tra" };
        if (dialog.ShowDialog(this) == DialogResult.OK) LoadFrom(dialog.FileName);
    }

    private void SaveAs()
    {
        using var dialog = new SaveFileDialog { Filter = "記録ファイル (*.tenazori)|*.tenazori|旧形式・マウスの移動とクリックのみ (*.tra)|*.tra", DefaultExt = "tenazori", FileName = _document.Name ?? "" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (TraceFile.IsLegacy(dialog.FileName) && (_document.Trace.Events.Length > 0 || _document.Trace.IntervalMs != AppSettings.DefaultInterval) &&
            MessageBox.Show(this, ".tra 形式では、ホイール・キーボードの操作と記録間隔は保存されません。続けますか？", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        try
        {
            TraceFile.Save(dialog.FileName, _document.Trace);
            _document = _document with { Name = Path.GetFileNameWithoutExtension(dialog.FileName) };
            _message.Text = "保存しました";
            UpdateNormalPage();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "保存できませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
