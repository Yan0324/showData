using showData.Services.Input;
using Xunit;

namespace showData.Tests;

public class TextEditingTests
{
    [Fact]
    public void Insert_into_empty_appends_and_moves_caret()
    {
        var (text, caret) = TextEditing.Insert("", 0, 0, "1");
        Assert.Equal("1", text);
        Assert.Equal(1, caret);
    }

    [Fact]
    public void Insert_in_middle_keeps_surrounding_text()
    {
        var (text, caret) = TextEditing.Insert("149", 1, 1, "5");
        Assert.Equal("1549", text);
        Assert.Equal(2, caret);
    }

    [Fact]
    public void Insert_replaces_selection()
    {
        // "12.345" 的 [2,6) 是 ".345"，整段被 "0" 替换
        var (text, caret) = TextEditing.Insert("12.345", 2, 6, "0");
        Assert.Equal("120", text);
        Assert.Equal(3, caret);
    }

    [Fact]
    public void Insert_normalizes_reversed_selection()
    {
        var (text, caret) = TextEditing.Insert("abcd", 3, 1, "X");
        Assert.Equal("aXd", text);
        Assert.Equal(2, caret);
    }

    [Fact]
    public void Insert_clamps_out_of_range_selection()
    {
        var (text, caret) = TextEditing.Insert("ab", 99, 99, "c");
        Assert.Equal("abc", text);
        Assert.Equal(3, caret);
    }

    [Fact]
    public void Insert_handles_null_text()
    {
        var (text, caret) = TextEditing.Insert(null, 0, 0, "abc");
        Assert.Equal("abc", text);
        Assert.Equal(3, caret);
    }

    [Fact]
    public void Backspace_removes_char_before_caret()
    {
        var (text, caret) = TextEditing.Backspace("123", 3, 3);
        Assert.Equal("12", text);
        Assert.Equal(2, caret);
    }

    [Fact]
    public void Backspace_removes_selection()
    {
        var (text, caret) = TextEditing.Backspace("12345", 1, 4);
        Assert.Equal("15", text);
        Assert.Equal(1, caret);
    }

    [Fact]
    public void Backspace_at_start_is_noop()
    {
        var (text, caret) = TextEditing.Backspace("7", 0, 0);
        Assert.Equal("7", text);
        Assert.Equal(0, caret);
    }

    [Fact]
    public void Backspace_on_empty_is_noop()
    {
        var (text, caret) = TextEditing.Backspace("", 0, 0);
        Assert.Equal("", text);
        Assert.Equal(0, caret);
    }

    [Fact]
    public void Typing_a_symbol_survives_roundtrip()
    {
        var (text, caret) = TextEditing.Insert("", 0, 0, "%");
        Assert.Equal("%", text);
        Assert.Equal(1, caret);
    }
}
