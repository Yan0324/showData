using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace showData.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // kiosk 环境（Ubuntu Server）没有系统输入法/键盘：任何可编辑文本框获得焦点就弹出屏幕键盘。
        AddHandler(GotFocusEvent, OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
        Tabs.SelectionChanged += (_, _) => HideKeyboard();
        Keyboard.CloseRequested += (_, _) => HideKeyboard();
    }

    /// <summary>
    /// kiosk 屏幕常常比设计尺寸小（如 1280×720）：窗口固定 1200×800 且不可缩放时，
    /// 上下会被裁到屏幕外，底部停靠的屏幕键盘就点不到了。打开时把尺寸钳进工作区。
    /// </summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        var area = Screens.Primary?.WorkingArea;
        if (area is not { } rect || rect.Width <= 0 || rect.Height <= 0) return;

        var scaling = RenderScaling <= 0 ? 1.0 : RenderScaling;
        Width = Math.Min(Width, rect.Width / scaling);
        Height = Math.Min(Height, rect.Height / scaling);

        // 改尺寸后要重新居中，否则窗口仍按原尺寸的屏幕中心定位，会偏出屏幕。
        var pixelWidth = (int)Math.Round(Width * scaling);
        var pixelHeight = (int)Math.Round(Height * scaling);
        Position = new PixelPoint(
            rect.X + Math.Max(0, (rect.Width - pixelWidth) / 2),
            rect.Y + Math.Max(0, (rect.Height - pixelHeight) / 2));
    }

    private void OnGotFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not TextBox { IsReadOnly: false } textBox) return;
        Keyboard.Attach(textBox);
        Keyboard.IsVisible = true;
    }

    private void OnToggleKeyboard(object? sender, RoutedEventArgs e)
    {
        if (Keyboard.IsVisible)
        {
            HideKeyboard();
            return;
        }

        // 优先续用上次编辑的文本框；没有则用当前焦点所在的文本框。
        var target = Keyboard.Target ?? FocusManager?.GetFocusedElement() as TextBox;
        if (target is null) return;

        Keyboard.Attach(target);
        Keyboard.IsVisible = true;
        target.Focus();
    }

    private void HideKeyboard() => Keyboard.IsVisible = false;
}
