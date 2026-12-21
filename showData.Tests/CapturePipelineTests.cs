using Microsoft.Extensions.Logging.Abstractions;
using showData.Models;
using showData.Services;
using showData.Services.Gpio;
using showData.Services.Sensor;
using showData.Services.Storage;
using Xunit;

namespace showData.Tests;

/// <summary>
/// 走真实采集/分段/写库链路：每个信号都必须产出一条记录，信号来得再密也不丢、不阻塞。
/// </summary>
public class CapturePipelineTests
{
    [Fact]
    public async Task Every_signal_produces_one_record_even_when_signals_are_rapid()
    {
        var dbPath = Path.Combine(AppContext.BaseDirectory, $"weighsense-{Guid.NewGuid():N}.db");
        var config = new AppConfig
        {
            Trigger = { Mode = "Gpio" },
            Capture = { IdleTimeoutMs = 300 },
            Sensor = { PollIntervalMs = 20 }
        };
        var configService = new AppConfigService(config);
        var repo = new MeasurementRepository(dbPath);
        await repo.InitializeAsync();
        StandardConfigService? standards = null;
        AcquisitionService? acquisition = null;
        TestRunService? testRun = null;
        try
        {
            standards = new StandardConfigService();
            var sensor = new SimulatedSensorClient();
            acquisition = new AcquisitionService(sensor, configService, NullLogger<AcquisitionService>.Instance);
            await acquisition.StartAsync(default);

            testRun = new TestRunService(repo, standards, sensor, acquisition, configService,
                NullLogger<TestRunService>.Instance);
            var product = new TestStandard { Id = "P3", Name = "产品", NominalG = 20, ToleranceG = 0.2 };
            testRun.Start(product);
            sensor.Place(product.NominalMg);
            await Task.Delay(800);

            const int signals = 8;
            for (var i = 0; i < signals; i++)
            {
                var status = testRun.TryTrigger(new GpioTriggerEvent("gpio/input/trigger", $"t-{i}", 1, "I1", 1, i));
                Assert.Equal(TriggerAcceptStatus.Accepted, status);
                await Task.Delay(80);
            }

            // 最后一个信号由空闲超时收尾；停止时把会话结束，写队列落完。
            await Task.Delay(600);
            await testRun.StopAsync();

            var rows = await repo.QueryAllWithCurvesAsync(null, null, null);
            Assert.Equal(signals, rows.Count);
            Assert.All(rows, r =>
            {
                Assert.Equal(MeasurementStatus.Recorded, r.Status);
                Assert.Null(r.StableMs);
                Assert.Null(r.DeviationMg);
                Assert.NotNull(r.DurationMs);
                Assert.NotNull(r.SampleCount);
            });
            Assert.Contains(rows, r => r.Curve.Count > 0);
            Assert.All(rows.Where(r => r.Curve.Count > 0),
                r => Assert.Equal(r.Curve[0].OffsetMs, r.Curve.Min(p => p.OffsetMs)));
        }
        finally
        {
            if (testRun is not null) await testRun.StopAsync();
            if (acquisition is not null) await acquisition.StopAsync(default);
            standards?.Dispose();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                try { File.Delete(dbPath + suffix); } catch { /* 忽略 */ }
            }
        }
    }
}
