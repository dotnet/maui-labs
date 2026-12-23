using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Maui.DevFlow.Driver;

namespace Microsoft.Maui.Cli.DevFlow;

/// <summary>
/// Turns the movement a scroll reported into text and JSON, so a caller stepping through a list by
/// delta learns when the view stopped moving at the end of its range.
/// </summary>
internal static class ScrollOutcome
{
    /// <summary>
    /// <paramref name="successMessage"/>, followed by how far the view really moved when the agent
    /// measured it — or that nothing moved because the view is already at the end of its range.
    /// </summary>
    public static string Describe(ActionResult result, string successMessage)
    {
        return result.Scrolled switch
        {
            false => $"{successMessage} Nothing moved: the view is already at the end of its scrollable range in that direction.",
            true => $"{successMessage} Moved by dx={Format(result.ActualDeltaX)}, dy={Format(result.ActualDeltaY)}.",
            _ => successMessage
        };
    }

    /// <summary>The JSON line of a scroll: success, action and element, plus the measured movement when there is one.</summary>
    public static JsonObject ToJson(ActionResult result, string? elementId)
    {
        var json = new JsonObject
        {
            ["success"] = result.Success,
            ["action"] = "Scrolled",
            ["elementId"] = elementId
        };
        if (result.Scrolled is { } scrolled)
        {
            json["scrolled"] = scrolled;
            json["actualDeltaX"] = result.ActualDeltaX ?? 0;
            json["actualDeltaY"] = result.ActualDeltaY ?? 0;
        }
        if (!result.Success && result.Error is { } error)
            json["error"] = error;
        return json;
    }

    private static string Format(double? value) => (value ?? 0).ToString("0.##", CultureInfo.InvariantCulture);
}
