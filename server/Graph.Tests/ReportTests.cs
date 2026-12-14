using Graph.Domain;
using Graph.Core.Testing;
using Xunit;

namespace Graph.Tests;

public class ReportTests
{
    static readonly CodeGraph suite = new([new Node("1", "test", "Check", "Suite", null, "test.cs", 1, 2, "hash", "Demo.Suite.Check")], [], []);
    const string Report = """
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <TestDefinitions><UnitTest id="t"><TestMethod className="Demo.Suite" name="Check" /></UnitTest></TestDefinitions>
          <Results>
            <UnitTestResult testId="t" outcome="Passed" duration="00:00:00.015" />
            <UnitTestResult testId="t" outcome="Failed"><Output><ErrorInfo><Message>failed</Message></ErrorInfo></Output></UnitTestResult>
            <UnitTestResult testId="other" outcome="Passed"/>
          </Results>
        </TestRun>
        """;

    /// <summary>Keeps failures in parameterized tests</summary>
    [Fact]
    public void PreservesCases()
    {
        var run = TrxReader.Read(Report, suite, "v1", "TRX");
        Assert.Equal(2, run.Results.Count);
        Assert.Equal(1, run.Unmatched);
        Assert.Equal(15, run.Results[0].Milliseconds);
        Assert.Equal("failed", run.Results[1].Outcome);
        Assert.Equal("failed", run.Results[1].Error);
    }

    /// <summary>Leaves unverified runs unlinked</summary>
    [Fact]
    public void DoesNotGuessVersion() => Assert.Null(TrxReader.Read(Report, suite, null, "TRX").Fingerprint);

    /// <summary>Rejects reports without individual results</summary>
    [Fact]
    public void RejectsEmptyReport() =>
        Assert.Throws<ArgumentException>(() => TrxReader.Read("<TestRun/>", suite, null, "TRX"));

    /// <summary>Turns test names into readable labels</summary>
    [Fact]
    public void ExplainsNames() => Assert.Equal("Reject Empty Order", TestDiscovery.Humanize("RejectEmptyOrder"));
}
