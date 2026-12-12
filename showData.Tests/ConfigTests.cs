using showData.Models;
using showData.Services;
using Xunit;

namespace showData.Tests;

public class ConfigTests
{
    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var doc = new StandardsDocument
        {
            Standards =
            {
                new TestStandard { Id = "W1", NominalG = 1, ToleranceG = 0.01 },
                new TestStandard { Id = "W1", NominalG = 2, ToleranceG = 0.01 }
            }
        };
        Assert.Throws<InvalidDataException>(() => StandardConfigService.Validate(doc));
    }

    [Fact]
    public void Non_positive_nominal_is_rejected()
    {
        var doc = new StandardsDocument
        {
            Standards = { new TestStandard { Id = "W0", NominalG = 0, ToleranceG = 0.01 } }
        };
        Assert.Throws<InvalidDataException>(() => StandardConfigService.Validate(doc));
    }

    [Fact]
    public void Default_standards_are_valid()
    {
        var doc = StandardConfigService.CreateDefault();
        StandardConfigService.Validate(doc);
        Assert.Contains(doc.Standards, s => s.Id == "P1");
        Assert.Equal(3, doc.Standards.Count);
    }
}
