using showData.Models;
using showData.Services.Storage;
using Xunit;

namespace showData.Tests;

public class RecordsQueryTests
{
    [Fact]
    public async Task Filters_by_product_and_date()
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"weighsense-{Guid.NewGuid():N}.db");
        try
        {
            var repo = new MeasurementRepository(path);
            await repo.InitializeAsync();
            var now = DateTimeOffset.Now;
            await repo.InsertAsync(new Measurement
            {
                StandardId = "P1", NominalMg = 5000, WeightMg = 5000,
                MeasuredAt = now, Status = MeasurementStatus.Valid
            });
            await repo.InsertAsync(new Measurement
            {
                StandardId = "P2", NominalMg = 10000, WeightMg = 10000,
                MeasuredAt = now, Status = MeasurementStatus.Valid
            });
            await repo.InsertAsync(new Measurement
            {
                StandardId = "P1", NominalMg = 5000, WeightMg = 5000,
                MeasuredAt = now.AddDays(-1), Status = MeasurementStatus.Valid
            });

            var today = new DateTimeOffset(now.Date, TimeZoneInfo.Local.GetUtcOffset(now.Date));
            var rows = await repo.QueryAsync("P1", today, today.AddDays(1));
            Assert.Single(rows);
            Assert.Equal("P1", rows[0].StandardId);

            var all = await repo.QueryAsync(null, null, null);
            Assert.Equal(3, all.Count);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                try { File.Delete(path + suffix); } catch { }
            }
        }
    }
}
