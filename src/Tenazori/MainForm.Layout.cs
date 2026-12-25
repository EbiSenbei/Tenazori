namespace Tenazori;

/// <summary>画面の部品と配置。通常画面と、記録中・再生中・開始待ちで共用する画面を切り替える。</summary>
internal sealed partial class MainForm
{
    private const int PageWidth = 440, Inner = 400;
    private const string FontName = "Yu Gothic UI", BoldFontName = "Yu Gothic UI Semibold";

    // 通常画面
    private readonly Label _name = MakeLabel(11, true), _badge = MakeLabel(9), _length = MakeLabel(25, true), _lengthUnit = MakeLabel(11),
        _counts = MakeLabel(9.5f), _position = MakeLabel(9), _total = MakeLabel(9), _message = MakeLabel(9), _hotkeyWarning = new() { AutoSize = true, Font = new Font(FontName, 9f) }; // 長い説明は折り返す
    private readonly ActionButton _load = MakeSmallButton("開く"), _save = MakeSmallButton("保存");
    private readonly ActionButton _rec = MakeMainButton("● 記録", Palette.Record, "Alt + R", "記録");
    private readonly ActionButton _play = MakeMainButton("▶ 再生", Palette.Play, "Alt + P", "再生");
    private readonly StepBar _progress = new() { Dock = DockStyle.Fill, TickStyle = TickStyle.None, AutoSize = false, Height = 28, Margin = new Padding(0, 12, 0, 0), AccessibleName = "再生位置" };
    private readonly ComboBox _speed = MakeCombo(96, "再生の速さ");
    private readonly NumericUpDown _repeat = MakeNumber(1, AppSettings.MaxLoops, "くり返す回数");
    private readonly CheckBox _forever = MakeCheck("止めるまで続ける");
    private readonly CheckBox _keyboard = MakeCheck("キーボードも記録する");
    private readonly ActionButton _detailsToggle = MakeTextButton(210, HorizontalAlignment.Left), _undo = MakeTextButton(110, HorizontalAlignment.Right);

    // 詳細設定
    private readonly TableLayoutPanel _details = MakeGrid();
    private readonly NumericUpDown _countdown = MakeNumber(0, AppSettings.MaxCountdown, "開始までの待ち時間");
    private readonly ComboBox _interval = MakeCombo(190, "記録の細かさ");
    private readonly NumericUpDown _offsetX = MakeNumber(0, 0, "再生位置を右へ"), _offsetY = MakeNumber(0, 0, "再生位置を下へ");
    private readonly CheckBox _minimize = MakeCheck("操作中は最小化"), _topMost = MakeCheck("常に手前");

    // 記録中・再生中・開始待ち
    private readonly TableLayoutPanel _band = MakeColumn(24, 20, 24, 20);
    private readonly Label _state = MakeLabel(13, true), _round = MakeLabel(11), _clock = MakeLabel(42, true), _clockTotal = MakeLabel(15), _liveCounts = MakeLabel(10.5f);
    private readonly ThinProgress _liveProgress = new() { Height = 6, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 4) };
    private readonly ActionButton _stop = new("■ 記録を終了", ButtonLook.Outline, Palette.Record)
        { Inline = true, Height = 56, Dock = DockStyle.Fill, Font = new Font(BoldFontName, 12.5f), Margin = Padding.Empty };
    private readonly Label _liveNote = MakeLabel(9.5f);
    private readonly FlowLayoutPanel _escHint;

    private readonly TableLayoutPanel _normalPage = MakeColumn(20, 16, 20, 14), _livePage = MakeColumn(0, 0, 0, 0);

    private void BuildLayout()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        ForeColor = Palette.Text;
        Font = new Font(FontName, 10f);

        BuildNormalPage();
        BuildLivePage();
        // 切り替えても幅が変わらないよう、2 つの画面を同じ列に重ねる
        var pages = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        pages.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, PageWidth));
        pages.Controls.Add(_normalPage);
        pages.Controls.Add(_livePage);
        Controls.Add(pages);
        _livePage.Visible = false;
    }

    private void BuildNormalPage()
    {
        _name.AutoEllipsis = true;
        _name.MaximumSize = new Size(170, 24);
        _badge.Text = "未保存";
        _badge.ForeColor = Palette.BadgeText;
        _badge.BackColor = Palette.BadgeBack;
        _badge.Padding = new Padding(5, 1, 5, 1);
        _badge.Margin = new Padding(8, 0, 0, 0);
        _counts.ForeColor = _position.ForeColor = _total.ForeColor = Palette.SubText;
        _message.ForeColor = Palette.Play;
        _lengthUnit.Margin = new Padding(6, 24, 0, 0);
        _length.Margin = new Padding(0, 6, 0, 0);

        _normalPage.Controls.Add(MakeSides(MakeRow(_name, _badge), MakeRow(_load, _save)));
        _normalPage.Controls.Add(MakeRow(_length, _lengthUnit));
        _normalPage.Controls.Add(_counts);

        var main = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _rec.Margin = new Padding(0, 0, 6, 0);
        _play.Margin = new Padding(6, 0, 0, 0);
        main.Controls.Add(_rec);
        main.Controls.Add(_play);
        _normalPage.Controls.Add(main);

        _normalPage.Controls.Add(_progress);
        var times = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Fill, Margin = Padding.Empty };
        times.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        times.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        times.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60));
        _message.Anchor = AnchorStyles.None;
        _total.Anchor = AnchorStyles.Right;
        times.Controls.Add(_position);
        times.Controls.Add(_message);
        times.Controls.Add(_total);
        _normalPage.Controls.Add(times);

        TableLayoutPanel settings = MakeGrid();
        AddSetting(settings, "再生の速さ", _speed);
        _forever.Margin = new Padding(14, 3, 0, 0);
        AddSetting(settings, "くり返し", _repeat, MakeText("回"), _forever);
        _normalPage.Controls.Add(settings);

        _keyboard.Margin = new Padding(0, 12, 0, 0);
        _normalPage.Controls.Add(_keyboard);
        Label note = MakeText("パスワードも保存されます。入力するときはオフにしてください。");
        note.Font = new Font(FontName, 9f);
        note.ForeColor = Palette.SubText;
        note.Margin = new Padding(19, 2, 0, 0);
        _normalPage.Controls.Add(note);
        _hotkeyWarning.ForeColor = Palette.Record;
        _hotkeyWarning.MaximumSize = new Size(Inner, 0);
        _hotkeyWarning.Margin = new Padding(0, 10, 0, 0);
        _hotkeyWarning.Visible = false;
        _normalPage.Controls.Add(_hotkeyWarning);

        _normalPage.Controls.Add(new Panel { Height = 1, Dock = DockStyle.Fill, BackColor = Palette.Line, Margin = new Padding(0, 14, 0, 8) });
        _undo.Text = "前の記録に戻す";
        _normalPage.Controls.Add(MakeSides(_detailsToggle, _undo));

        AddSetting(_details, "開始までの待ち時間", _countdown, MakeText("秒"));
        AddSetting(_details, "記録の細かさ", _interval);
        AddSetting(_details, "再生位置の調整", MakeText("右へ"), _offsetX, MakeText("  下へ"), _offsetY);
        AddSetting(_details, "", MakeText("左・上へ動かすときはマイナスの値"));
        _topMost.Margin = new Padding(12, 3, 0, 0);
        AddSetting(_details, "ウィンドウ", _minimize, _topMost);
        _details.Margin = new Padding(0, 0, 0, 6);
        _details.Visible = false;
        _normalPage.Controls.Add(_details);
    }

    private void BuildLivePage()
    {
        foreach (Label label in new[] { _state, _round, _clock, _clockTotal, _liveCounts }) label.ForeColor = Color.White;
        _clock.Margin = new Padding(0, 2, 0, 0);
        _clockTotal.Margin = new Padding(12, 39, 0, 0);
        _band.Controls.Add(MakeSides(_state, _round));
        _band.Controls.Add(MakeRow(_clock, _clockTotal));
        _band.Controls.Add(_liveCounts);
        _band.Controls.Add(_liveProgress);
        _livePage.Controls.Add(_band);

        TableLayoutPanel below = MakeColumn(20, 18, 20, 16);
        below.Controls.Add(_stop);
        below.Controls.Add(_escHint);
        _liveNote.ForeColor = Palette.SubText;
        _liveNote.Margin = new Padding(0, 10, 0, 0);
        below.Controls.Add(_liveNote);
        _livePage.Controls.Add(below);
    }

    private static FlowLayoutPanel MakeEscHint()
    {
        Label key = MakeLabel(12, true), text = MakeText("キーで中断します");
        key.Text = "Esc";
        key.BorderStyle = BorderStyle.FixedSingle;
        key.BackColor = Color.FromArgb(0xF4, 0xF7, 0xF8);
        key.Padding = new Padding(12, 3, 12, 3);
        text.Margin = new Padding(8, 6, 0, 0);
        return MakeRow(key, text);
    }

    private static void AddSetting(TableLayoutPanel grid, string title, params Control[] controls)
    {
        Label label = MakeText(title);
        grid.Controls.Add(label);
        FlowLayoutPanel row = MakeRow(controls);
        row.Margin = new Padding(0, 4, 0, 4);
        grid.Controls.Add(row);
        label.Margin = new Padding(0, 8, 0, 0);
    }

    private static TableLayoutPanel MakeSides(Control left, Control right)
    {
        var sides = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sides.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        left.Anchor = AnchorStyles.Left;
        right.Anchor = AnchorStyles.Right;
        sides.Controls.Add(left);
        sides.Controls.Add(right);
        return sides;
    }

    private static TableLayoutPanel MakeColumn(int left, int top, int right, int bottom)
    {
        var column = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Dock = DockStyle.Fill,
            Margin = Padding.Empty, Padding = new Padding(left, top, right, bottom),
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return column;
    }

    private static TableLayoutPanel MakeGrid()
    {
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 134));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return grid;
    }

    private static FlowLayoutPanel MakeRow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    private static Label MakeLabel(float size, bool bold = false) =>
        new TightLabel { AutoSize = true, Margin = Padding.Empty, Font = new Font(bold ? BoldFontName : FontName, size), UseMnemonic = false };
    private static Label MakeText(string text)
    {
        Label label = MakeLabel(10);
        label.Text = text;
        label.Margin = new Padding(6, 4, 6, 0);
        return label;
    }
    private static CheckBox MakeCheck(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(0, 3, 0, 0) };
    private static ComboBox MakeCombo(int width, string name) =>
        new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Margin = Padding.Empty, AccessibleName = name };
    private static NumericUpDown MakeNumber(int min, int max, string name) =>
        new() { Minimum = min, Maximum = max, Width = 72, Margin = Padding.Empty, AccessibleName = name };
    private static ActionButton MakeSmallButton(string text) =>
        new(text, ButtonLook.Outline, Palette.Text) { Size = new Size(58, 32), Margin = new Padding(8, 0, 0, 0) };
    private static ActionButton MakeMainButton(string text, Color color, string shortcut, string name) =>
        new(text, ButtonLook.Filled, color, shortcut) { Height = 68, Dock = DockStyle.Fill, Font = new Font(BoldFontName, 13.5f), AccessibleName = name };
    private static ActionButton MakeTextButton(int width, HorizontalAlignment side) =>
        new("", ButtonLook.Text, Palette.Play) { Side = side, Size = new Size(width, 30), Margin = Padding.Empty };
}
