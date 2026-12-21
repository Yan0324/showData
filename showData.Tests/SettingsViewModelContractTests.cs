using showData.ViewModels;
using Xunit;

namespace showData.Tests;

/// <summary>
/// 设置页的「测试读取」靠 XAML 绑定这些名字；名字写错不会有编译错误，只会静默失效，
/// 所以用反射把绑定契约钉住。
/// </summary>
public class SettingsViewModelContractTests
{
    [Theory]
    [InlineData("ToggleTestReadCommand")]
    [InlineData("TestButtonText")]
    [InlineData("HasTestOutput")]
    [InlineData("TestLiveText")]
    [InlineData("TestStatsText")]
    public void Settings_view_model_exposes_test_read_binding_members(string name)
    {
        Assert.NotNull(typeof(SettingsViewModel).GetProperty(name));
    }
}
