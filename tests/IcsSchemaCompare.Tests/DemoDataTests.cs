using IcsSchemaCompare.Core;
using Xunit;

namespace IcsSchemaCompare.Tests;

public class DemoDataTests
{
    [Fact]
    public void DemoNumbersMatchTheMockup()
    {
        var source = DemoData.BuildSource();
        var target = DemoData.BuildTarget();
        var result = new SchemaComparer().Compare(source, target);

        Assert.Equal(4024, source.Objects.Count);
        Assert.Equal(270, result.ChangedCount);
        Assert.Equal(151, result.CountByStatus(DiffStatus.Different));
        Assert.Equal(86, result.CountByStatus(DiffStatus.OnlyInSource));
        Assert.Equal(33, result.CountByStatus(DiffStatus.OnlyInTarget));
        Assert.Equal(236, result.CountByKind(ObjectKind.StoredProcedure));
        Assert.Equal(18, result.CountByKind(ObjectKind.Table));
        Assert.Equal(9, result.CountByKind(ObjectKind.View));
        Assert.Equal(4, result.CountByKind(ObjectKind.Trigger));
        Assert.Equal(2, result.CountByKind(ObjectKind.Function));
        Assert.Equal(1, result.CountByKind(ObjectKind.Schema));
    }
}
