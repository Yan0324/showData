using System.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace showData.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public TestRunViewModel TestRun { get; }
    public RecordsViewModel Records { get; }
    public AnalysisViewModel Analysis { get; }
    public SettingsViewModel Settings { get; }

    [ObservableProperty] private int _selectedTab;

    public MainViewModel(TestRunViewModel testRun, RecordsViewModel records,
        AnalysisViewModel analysis, SettingsViewModel settings)
    {
        TestRun = testRun;
        Records = records;
        Analysis = analysis;
        Settings = settings;
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value == 1) Records.RefreshCommand.Execute(null);
        else if (value == 2) Analysis.RefreshCommand.Execute(null);
    }

    [RelayCommand]
    private void Exit() => Shutdown(0);

    [RelayCommand]
    private void Restart()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows 没有 start.sh 包装器，重启需要自己拉起新进程。
            try
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    Process.Start(new ProcessStartInfo(exe)
                    {
                        UseShellExecute = false,
                        WorkingDirectory = AppContext.BaseDirectory
                    });
                }
            }
            catch
            {
                // 拉起失败时仍然退出，避免窗口关不掉。
            }

            Shutdown(0);
            return;
        }

        // Linux 插件由 start.sh 包装：77 = 请求重启，脚本会在同一工作区重新拉起。
        Shutdown(77);
    }

    private static void Shutdown(int exitCode)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown(exitCode);
        }
    }
}
