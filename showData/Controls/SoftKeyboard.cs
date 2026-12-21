using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using showData.Services.Input;

namespace showData.Controls;

/// <summary>
/// 应用内屏幕输入法。kiosk 环境（Ubuntu Server，无系统输入法/键盘）下用它编辑 TextBox。
/// 只有数字、英文和几个必要符号；所有按键 <see cref="InputElement.Focusable"/> = false，
/// 因此点击键盘不会让 TextBox 失焦，光标位置得以保留。
/// </summary>
public sealed class SoftKeyboard : UserControl
{
    private static readonly string[] Digits = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
    private static readonly string[] Letters1 = { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" };
    private static readonly string[] Letters2 = { "a", "s", "d", "f", "g", "h", "j", "k", "l" };
    private static readonly string[] Letters3 = { "z", "x", "c", "v", "b", "n", "m" };
    private static readonly string[] Symbols1 = { "!", "@", "#", "$", "%", "^", "&", "*", "(", ")" };
    private static readonly string[] Symbols2 = { "-", "_", "=", "+", "[", "]", "{", "}", "<", ">" };
    private static readonly string[] Symbols3 = { ";", ":", "'", "\"", ",", ".", "/", "?", "|", "\\" };

    private const double KeyWidth = 48;
    private const double KeyHeight = 40;
    private const double KeySpacing = 5;

    private static readonly IBrush KeyBackground = Brush.Parse("#F1F5F9");
    private static readonly IBrush KeyBorder = Brush.Parse("#CBD5E1");
    private static readonly IBrush ActiveBackground = Brush.Parse("#DBEAFE");

    private readonly StackPanel _rows = new() { Spacing = KeySpacing, HorizontalAlignment = HorizontalAlignment.Center };

    private TextBox? _target;
    private bool _shift;
    private bool _symbols;

    /// <summary>用户点了「完成」或「收起」。</summary>
    public event EventHandler? CloseRequested;

    /// <summary>当前接收输入的文本框；为 null 时键盘无输入目标。</summary>
    public TextBox? Target => _target;

    public SoftKeyboard()
    {
        Content = new Border
        {
            Background = Brush.Parse("#FFFFFF"),
            BorderBrush = KeyBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 10),
            BoxShadow = BoxShadows.Parse("0 4 16 0 #22000000"),
            Child = _rows
        };

        Rebuild();
    }

    /// <summary>把键盘指向某个文本框。</summary>
    public void Attach(TextBox? target) => _target = target;

    private void Rebuild()
    {
        _rows.Children.Clear();
        if (_symbols) BuildSymbolPage();
        else BuildLetterPage();

        var bottom = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = KeySpacing,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, KeySpacing, 0, 0)
        };
        bottom.Children.Add(Key(_symbols ? "英文" : "符号", TogglePage, 64));
        bottom.Children.Add(Key("空格", () => Press(" "), 150));
        bottom.Children.Add(Key("退格", Backspace, 64));
        bottom.Children.Add(Key("清空", ClearTarget, 64));
        bottom.Children.Add(Key("完成", () => CloseRequested?.Invoke(this, EventArgs.Empty), 64));
        _rows.Children.Add(bottom);
    }

    private void BuildLetterPage()
    {
        AddRow(Digits);
        AddRow(Letters1);
        AddRow(Letters2);

        var last = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = KeySpacing,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        last.Children.Add(Key("大写", ToggleShift, 64, _shift));
        foreach (var letter in Letters3) last.Children.Add(LetterKey(letter));
        _rows.Children.Add(last);
    }

    private void BuildSymbolPage()
    {
        AddRow(Symbols1);
        AddRow(Symbols2);
        AddRow(Symbols3);
    }

    private void AddRow(string[] keys)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = KeySpacing,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        foreach (var key in keys) row.Children.Add(Key(key, () => Press(key)));
        _rows.Children.Add(row);
    }

    private Button LetterKey(string letter) => _shift
        ? Key(letter.ToUpperInvariant(), () => Press(letter.ToUpperInvariant()))
        : Key(letter, () => Press(letter));

    private Button Key(string label, Action action, double width = KeyWidth, bool active = false)
    {
        var button = new Button
        {
            Content = label,
            Width = width,
            Height = KeyHeight,
            FontSize = 15,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            // 关键：不抢焦点，TextBox 的光标与选区才不会丢。
            Focusable = false,
            Background = active ? ActiveBackground : KeyBackground,
            BorderBrush = KeyBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6)
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void ToggleShift()
    {
        _shift = !_shift;
        Rebuild();
    }

    private void TogglePage()
    {
        _symbols = !_symbols;
        Rebuild();
    }

    private void Press(string text)
    {
        if (_target is null) return;
        var (next, caret) = TextEditing.Insert(_target.Text, _target.SelectionStart, _target.SelectionEnd, text);
        Apply(next, caret);
    }

    private void Backspace()
    {
        if (_target is null) return;
        var (next, caret) = TextEditing.Backspace(_target.Text, _target.SelectionStart, _target.SelectionEnd);
        Apply(next, caret);
    }

    private void ClearTarget()
    {
        if (_target is null) return;
        Apply(string.Empty, 0);
    }

    private void Apply(string text, int caret)
    {
        if (_target is null) return;
        _target.Text = text;
        _target.CaretIndex = caret;
        _target.SelectionStart = caret;
        _target.SelectionEnd = caret;
    }
}
