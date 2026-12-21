namespace showData.Services.Input;

/// <summary>
/// 屏幕输入法的纯文本编辑逻辑：在指定选区处插入/退格，返回新文本与新光标位置。
/// 不依赖任何 UI 类型，便于单元测试；控件只负责把结果写回 TextBox。
/// </summary>
public static class TextEditing
{
    /// <summary>在 [selectionStart, selectionEnd) 处插入 insert，选区被替换；光标落在插入内容之后。</summary>
    public static (string Text, int Caret) Insert(string? text, int selectionStart, int selectionEnd, string insert)
    {
        var current = text ?? string.Empty;
        var (start, end) = Normalize(current.Length, selectionStart, selectionEnd);
        var next = string.Concat(current.AsSpan(0, start), insert.AsSpan(), current.AsSpan(end));
        return (next, start + insert.Length);
    }

    /// <summary>退格：有选区时删除选区，否则删除光标前一个字符。</summary>
    public static (string Text, int Caret) Backspace(string? text, int selectionStart, int selectionEnd)
    {
        var current = text ?? string.Empty;
        var (start, end) = Normalize(current.Length, selectionStart, selectionEnd);
        if (start != end)
        {
            return (string.Concat(current.AsSpan(0, start), current.AsSpan(end)), start);
        }

        if (start == 0) return (current, 0);
        return (string.Concat(current.AsSpan(0, start - 1), current.AsSpan(start)), start - 1);
    }

    /// <summary>把选区两端夹到文本范围内，并交换顺序使 Start &lt;= End。</summary>
    private static (int Start, int End) Normalize(int length, int selectionStart, int selectionEnd)
    {
        var a = Math.Clamp(selectionStart, 0, length);
        var b = Math.Clamp(selectionEnd, 0, length);
        return a <= b ? (a, b) : (b, a);
    }
}
