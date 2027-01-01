using System.Text;

namespace Microsoft.Maui.Testing.Tests;

[TestClass]
public sealed class MauiTestAppleHostTests
{
    [TestMethod]
    public void WriteResultsPathForTestLauncher_TrxReport_WritesUnprefixedLine()
    {
        using var standardOutput = new MemoryStream();

        MauiTestAppleHost.WriteResultsPathForTestLauncher(standardOutput, "/Documents/TestResults/run 1.trx");

        CollectionAssert.AreEqual(
            Encoding.UTF8.GetBytes("TEST_RESULT: resultsPath=/Documents/TestResults/run 1.trx\n"),
            standardOutput.ToArray());
    }

    [TestMethod]
    public void WriteResultsPathForTestLauncher_NoTrxReport_WritesNothing()
    {
        using var standardOutput = new MemoryStream();

        MauiTestAppleHost.WriteResultsPathForTestLauncher(standardOutput, trxReportPath: null);

        Assert.AreEqual(0, standardOutput.Length);
    }
}
