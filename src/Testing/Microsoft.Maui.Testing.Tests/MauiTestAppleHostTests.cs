using System.Text;

namespace Microsoft.Maui.Testing.Tests;

[TestClass]
public sealed class MauiTestAppleHostTests
{
    [TestMethod]
    public async Task WaitForWindowSceneAsync_SceneConnectsLater_CompletesOnlyThen()
    {
        var connectedSource = new TaskCompletionSource();

        var waitTask = MauiTestAppleHost.WaitForWindowSceneAsync(connectedSource.Task, TimeSpan.FromMinutes(1));

        Assert.IsFalse(waitTask.IsCompleted);
        connectedSource.SetResult();
        await waitTask;
    }

    [TestMethod]
    public async Task WaitForWindowSceneAsync_NoSceneWithinTimeLimit_ThrowsTimeoutException()
    {
        var connectedSource = new TaskCompletionSource();

        var exception = await Assert.ThrowsExactlyAsync<TimeoutException>(
            () => MauiTestAppleHost.WaitForWindowSceneAsync(connectedSource.Task, TimeSpan.FromMilliseconds(10)));

        StringAssert.Contains(exception.Message, "so no tests ran");
    }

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
