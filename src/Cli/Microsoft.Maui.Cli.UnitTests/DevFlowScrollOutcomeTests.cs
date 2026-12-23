using Microsoft.Maui.Cli.DevFlow;
using Microsoft.Maui.DevFlow.Driver;
using Xunit;

namespace Microsoft.Maui.Cli.UnitTests;

/// <summary>
/// The CLI and maui_scroll pass on the movement the agent measured, so a delta-scroll loop learns
/// when the list stopped moving at its end instead of reading a plain "success".
/// </summary>
public class DevFlowScrollOutcomeTests
{
    private static ActionResult Ok(bool? scrolled, double? dx = null, double? dy = null)
        => new(Success: true, StatusCode: 200, Reason: null, Retryable: false, TransportFailure: false)
        {
            Scrolled = scrolled,
            ActualDeltaX = dx,
            ActualDeltaY = dy
        };

    [Fact]
    public void Describe_AtTheEnd_SaysNothingMoved()
    {
        var text = ScrollOutcome.Describe(Ok(false, 0, 0), "Scrolled successfully.");

        Assert.Contains("Nothing moved", text);
    }

    [Fact]
    public void Describe_Measured_NamesTheRealDistance()
    {
        var text = ScrollOutcome.Describe(Ok(true, 0, -37.5), "Scrolled successfully.");

        Assert.Contains("dy=-37.5", text);
    }

    [Fact]
    public void Describe_Unmeasured_KeepsTheMessage()
    {
        Assert.Equal("Scrolled successfully.", ScrollOutcome.Describe(Ok(null), "Scrolled successfully."));
    }

    [Fact]
    public void ToJson_CarriesTheMovementOnlyWhenMeasured()
    {
        var measured = ScrollOutcome.ToJson(Ok(false, 0, 0), "list");
        var unmeasured = ScrollOutcome.ToJson(Ok(null), "list");

        Assert.False(measured["scrolled"]!.GetValue<bool>());
        Assert.Equal(0, measured["actualDeltaY"]!.GetValue<double>());
        Assert.False(unmeasured.ContainsKey("scrolled"));
        Assert.True(unmeasured["success"]!.GetValue<bool>());
    }
}
