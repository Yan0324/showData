using showData.Models;
using showData.Services;
using Xunit;

namespace showData.Tests;

public class CurveCodecTests
{
    [Fact]
    public void Roundtrip_preserves_points()
    {
        var points = new List<CurvePoint>
        {
            new(0, 0),
            new(20, 1200),
            new(40, 5400),
            new(60, 99980),
            new(80, 100002),
            new(2000, 100001)
        };

        var data = CurveCodec.Encode(points);
        var decoded = CurveCodec.Decode(data);

        Assert.Equal(points.Count, decoded.Count);
        for (var i = 0; i < points.Count; i++)
        {
            Assert.Equal(points[i].OffsetMs, decoded[i].OffsetMs);
            Assert.Equal(points[i].WeightMg, decoded[i].WeightMg);
        }
    }

    [Fact]
    public void Empty_curve_roundtrips()
    {
        var decoded = CurveCodec.Decode(CurveCodec.Encode(Array.Empty<CurvePoint>()));
        Assert.Empty(decoded);
    }
}
