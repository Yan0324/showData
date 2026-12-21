using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using showData.Services;
using showData.Services.Sensor;
using showData.Services.Storage;
using showData.ViewModels;
using showData.Views;

namespace showData;

public partial class App : Application
{
    private IHost? _host;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _host = Host.CreateDefaultBuilder()
                .ConfigureLogging(logging =>
                {
                    // 默认会加 Windows EventLog；无写入权限时反而会把后台服务打挂。
                    logging.ClearProviders();
                    logging.AddSimpleConsole(options => options.SingleLine = true);
                    logging.SetMinimumLevel(LogLevel.Information);
                })
                .ConfigureServices(services =>
                {
                    services.AddSingleton<AppConfigService>();
                    services.AddSingleton<StandardConfigService>();
                    services.AddSingleton<MeasurementRepository>();
                    services.AddSingleton<ISensorClient>(sp =>
                    {
                        var options = sp.GetRequiredService<AppConfigService>().Config.Sensor;
                        return string.Equals(options.Mode, "ModbusRtu", StringComparison.OrdinalIgnoreCase)
                            ? new ModbusRtuSensorClient(options)
                            : new SimulatedSensorClient();
                    });
                    services.AddSingleton<AcquisitionService>();
                    services.AddHostedService(sp => sp.GetRequiredService<AcquisitionService>());
                    services.AddSingleton<TestRunService>();
                    services.AddSingleton<showData.Services.Export.ExportService>();
                    services.AddSingleton<GpioTriggerService>();
                    services.AddHostedService(sp => sp.GetRequiredService<GpioTriggerService>());
                    services.AddSingleton<TestRunViewModel>();
                    services.AddSingleton<RecordsViewModel>();
                    services.AddSingleton<SettingsViewModel>();
                    services.AddSingleton<MainViewModel>();
                })
                .Build();

            _host.Start();
            _host.Services.GetRequiredService<MeasurementRepository>().InitializeAsync().GetAwaiter().GetResult();

            desktop.MainWindow = new MainWindow
            {
                DataContext = _host.Services.GetRequiredService<MainViewModel>()
            };

            desktop.Exit += (_, _) =>
            {
                // 不在 UI 线程上直接同步等待，避免 StopAsync 的续体回到 UI 线程造成死锁。
                Task.Run(async () =>
                {
                    try
                    {
                        await _host.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                    }
                    finally
                    {
                        _host.Dispose();
                    }
                }).GetAwaiter().GetResult();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
