using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Microsoft.Maui.Cli.DevFlow.Mcp;

namespace Microsoft.Maui.Cli.DevFlow.Mcp.Tools;

[McpServerToolType]
public sealed class InteractionTools
{
	[McpServerTool(Name = "maui_tap"), Description("Tap a UI element by its visual tree ID. Use maui_tree to discover element IDs. " +
		"Pass x and y to tap a point inside the element instead: this is how to tap content drawn on a canvas — " +
		"SkiaSharp's SKCanvasView, GraphicsView, Syncfusion charts and other drawn controls — which has no element ID of its own. " +
		"Use the element's bounds from maui_tree (and a screenshot) to pick the point. " +
		"On iOS and Mac Catalyst a point tap needs the app to enable synthetic touch; check agent status capabilities.syntheticTouch.")]
	public static async Task<string> Tap(
		McpAgentSession session,
		[Description("Element ID from the visual tree")] string elementId,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null,
		[Description("Tap at this X inside the element, in device-independent units from its left edge. Requires y.")] double? x = null,
		[Description("Tap at this Y inside the element, in device-independent units from its top edge. Requires x.")] double? y = null,
		[Description("Button: primary (default) or secondary (MAUI tap recognizer only; no coordinates).")] string? button = null)
	{
		if (x.HasValue != y.HasValue)
			return "Tap at a point needs both 'x' and 'y'.";
		if (button is not (null or "primary" or "secondary"))
			throw new McpException("Button must be 'primary' or 'secondary'.");
		if (button == "secondary" && x.HasValue)
			throw new McpException("Secondary tap cannot be combined with 'x' and 'y'.");

		using var agent = await session.GetAgentClientAsync(agentPort);
		if (x is { } px && y is { } py)
		{
			var pointResult = await agent.TapResultAsync(elementId, px, py, captureEpoch, registryGeneration);
			return McpActionResult.RequireSuccess(
				pointResult,
				$"Tapped element '{elementId}' at ({px:0.#}, {py:0.#}).",
				$"Failed to tap element '{elementId}' at ({px:0.#}, {py:0.#}). {pointResult.Error}".TrimEnd());
		}

		var result = await agent.TapResultAsync(elementId, captureEpoch, registryGeneration, button ?? "primary");
		return McpActionResult.RequireSuccess(
			result,
			button == "secondary" ? $"Secondary tapped element '{elementId}'." : $"Tapped element '{elementId}' successfully.",
			$"Failed to tap element '{elementId}'. {result.Error ?? "Element may not exist or is not tappable."}");
	}

	[McpServerTool(Name = "maui_fill"), Description("Fill text into an Entry, Editor, or SearchBar element. Replaces existing text.")]
	public static async Task<string> Fill(
		McpAgentSession session,
		[Description("Element ID from the visual tree")] string elementId,
		[Description("Text to fill into the element")] string text,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null)
	{
		using var agent = await session.GetAgentClientAsync(agentPort);
		var result = await agent.FillResultAsync(
			elementId,
			text,
			captureEpoch,
			registryGeneration);
		return McpActionResult.RequireSuccess(
			result,
			$"Filled element '{elementId}' with text.",
			$"Failed to fill element '{elementId}'. Element may not exist or is not a text input.");
	}

	[McpServerTool(Name = "maui_clear"), Description("Clear text from an Entry, Editor, or SearchBar element.")]
	public static async Task<string> Clear(
		McpAgentSession session,
		[Description("Element ID from the visual tree")] string elementId,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null)
	{
		using var agent = await session.GetAgentClientAsync(agentPort);
		var result = await agent.ClearResultAsync(elementId, captureEpoch, registryGeneration);
		return McpActionResult.RequireSuccess(
			result,
			$"Cleared element '{elementId}' successfully.",
			$"Failed to clear element '{elementId}'.");
	}

	[McpServerTool(Name = "maui_key"), Description("Send a key press to an element. Supported keys for Entry/Editor/SearchBar: 'enter' (submit or newline), 'backspace' (delete last character). Use 'text' parameter to type characters. For reliable behavior, provide an element ID; omitting it may have no effect depending on the agent/platform implementation.")]
	public static async Task<string> Key(
		McpAgentSession session,
		[Description("Key to press: 'enter', 'return', 'backspace', 'delete'")] string key,
		[Description("Target element ID. Optional, but omitting it may result in no action; provide an element ID for reliable behavior.")] string? elementId = null,
		[Description("Text to type character by character into the element")] string? text = null,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null)
	{
		using var agent = await session.GetAgentClientAsync(agentPort);
		var result = await agent.KeyResultAsync(
			key,
			elementId,
			text,
			captureEpoch,
			registryGeneration);
		var successMessage = elementId is not null
			? $"Sent key '{key}' to element '{elementId}'."
			: $"Sent key '{key}' without a target element; it may have had no effect.";
		return McpActionResult.RequireSuccess(
			result,
			successMessage,
			$"Failed to send key '{key}'. The target element may not support keyboard input, or no target element was provided.");
	}

	private static readonly string[] ValidGestureTypes = ["tap", "doubletap", "longpress", "swipe", "pan", "drag", "pinch", "rotate"];
	private static readonly string[] ValidGestureDirections = ["up", "down", "left", "right"];

	[McpServerTool(Name = "maui_gesture"), Description(
		"Perform a touch gesture on the app. Types: 'pinch' (zoom — use 'scale', e.g. 2.0 to zoom in, 0.5 to zoom out), " +
		"'rotate' (use 'rotation' in degrees), 'pan' (drag — use deltaX/deltaY, or direction + distance), " +
		"'drag' with x/y (a real touch pressed at that point on the element and moved to toX/toY, to a drop target toElementId, " +
		"or by deltaX/deltaY — use it to move a custom slider's thumb, reorder items, or drop onto a target, and to test what a " +
		"finger really does: a plain 'pan' may invoke the MAUI recognizer directly, skipping the touch pipeline), " +
		"'swipe' (flick — requires direction), 'doubletap', 'longpress', and 'tap'. " +
		"Use maui_tap for simple taps and maui_scroll for scrolling a list; this tool is for real gestures. " +
		"Each gesture is first sent to a matching MAUI gesture recognizer on the element or its ancestors, and if there is " +
		"none it is injected natively at the platform view — which is how pinch-to-zoom works on Maps, WebViews and other " +
		"controls that handle gestures internally, including canvases such as GraphicsView that take touches directly " +
		"(on iOS and Mac Catalyst only when the app enables synthetic touch; check agent status capabilities.syntheticTouch first). " +
		"Use maui_tree first to find the element ID; the 'gestures' field on each " +
		"element lists the recognizers it has. Omitting elementId aims non-tap gestures at the current page; tap requires an element ID.")]
	public static async Task<string> Gesture(
		McpAgentSession session,
		[Description("Gesture type: 'pinch', 'rotate', 'pan', 'swipe', 'doubletap', 'longpress', or 'tap'")] string type,
		[Description("Target element ID from maui_tree. Required for tap; other gestures target the current page when omitted.")] string? elementId = null,
		[Description("Direction for swipe/pan: 'up', 'down', 'left', or 'right'. Required for swipe.")] string? direction = null,
		[Description("Travel distance in device-independent pixels for swipe/pan when using 'direction'. Defaults to 120.")] double? distance = null,
		[Description("Gesture duration in milliseconds. Longer durations read as drags, shorter ones as flicks. Defaults to 200.")] int? durationMs = null,
		[Description("Pinch factor: 2.0 zooms in 2x, 0.5 zooms out by half. Required for pinch; defaults to 1.5.")] double? scale = null,
		[Description("Rotation in degrees, positive is clockwise. Used by 'rotate'; defaults to 90.")] double? rotation = null,
		[Description("Explicit horizontal pan distance in device-independent pixels. Overrides direction/distance.")] double? deltaX = null,
		[Description("Explicit vertical pan distance in device-independent pixels. Overrides direction/distance.")] double? deltaY = null,
		[Description("Gesture focal point X, element-relative from 0 (left) to 1 (right). Defaults to 0.5 (centre).")] double? originX = null,
		[Description("Gesture focal point Y, element-relative from 0 (top) to 1 (bottom). Defaults to 0.5 (centre).")] double? originY = null,
		[Description("Number of interpolation steps between gesture start and end. More steps are smoother. Defaults to 10.")] int? steps = null,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null,
		[Description("drag: press at this X on the element, device-independent units from its left edge. Requires y.")] double? x = null,
		[Description("drag: press at this Y on the element, device-independent units from its top edge. Requires x.")] double? y = null,
		[Description("drag: release at this X — on toElementId if given, otherwise on the element (may lie past its edge). Requires toY.")] double? toX = null,
		[Description("drag: release at this Y — on toElementId if given, otherwise on the element. Requires toX.")] double? toY = null,
		[Description("drag: element ID to drop onto; released at its centre unless toX/toY are given.")] string? toElementId = null,
		[Description("drag: hold the press this many milliseconds before moving, for long-press-to-drag.")] int? holdMs = null)
	{
		var normalizedType = (type ?? string.Empty).Trim().ToLowerInvariant().Replace("-", "").Replace("_", "");
		if (normalizedType == "zoom") normalizedType = "pinch";

		if (x.HasValue || y.HasValue || toX.HasValue || toY.HasValue || toElementId != null || holdMs.HasValue)
		{
			if (normalizedType is not ("drag" or "pan"))
				return "x, y, toX, toY, toElementId and holdMs apply to the 'drag' gesture only.";
			if (string.IsNullOrWhiteSpace(elementId))
				return "A drag from a point requires an 'elementId': x and y are measured from that element.";
			if (x is not { } px || y is not { } py)
				return "A drag from a point needs both 'x' and 'y'.";
			if (toX.HasValue != toY.HasValue)
				return "'toX' and 'toY' must be given together.";
			if (!string.IsNullOrEmpty(direction))
				return "A drag from a point takes toX/toY, toElementId, or deltaX/deltaY; not 'direction'.";
			if ((deltaX.HasValue || deltaY.HasValue) && (toX.HasValue || toElementId != null))
				return "Give the end of a drag once: toX/toY, toElementId, or deltaX/deltaY.";
			if (!deltaX.HasValue && !deltaY.HasValue && !toX.HasValue && toElementId == null)
				return "A drag from a point needs an end: toX/toY, toElementId, or deltaX/deltaY.";

			var endX = toX ?? (toElementId == null ? px + (deltaX ?? 0) : null);
			var endY = toY ?? (toElementId == null ? py + (deltaY ?? 0) : null);
			using var dragAgent = await session.GetAgentClientAsync(agentPort);
			var dragged = await dragAgent.DragAsync(
				elementId, px, py, endX, endY, toElementId, holdMs, durationMs, steps,
				captureEpoch, registryGeneration);
			var onto = toElementId != null ? $" onto '{toElementId}'" : "";
			return dragged.Success
				? $"Dragged element '{elementId}' from ({px:0.#}, {py:0.#}){onto} — injected natively on {dragged.Platform} ({dragged.Detail})."
				: $"Failed to drag element '{elementId}' from ({px:0.#}, {py:0.#}){onto}. {dragged.Error}".TrimEnd();
		}

		if (normalizedType == "drag") normalizedType = "pan";

		if (Array.IndexOf(ValidGestureTypes, normalizedType) < 0)
			return $"Unsupported gesture type '{type}'. Supported types: {string.Join(", ", ValidGestureTypes)}.";

		var normalizedDirection = direction?.Trim().ToLowerInvariant();
		if (normalizedDirection is not null && Array.IndexOf(ValidGestureDirections, normalizedDirection) < 0)
			return $"Unsupported direction '{direction}'. Supported directions: {string.Join(", ", ValidGestureDirections)}.";

		if (normalizedType == "swipe" && string.IsNullOrEmpty(normalizedDirection))
			return "Swipe gesture requires a 'direction' parameter ('up', 'down', 'left', 'right').";

		if (normalizedType == "tap" && string.IsNullOrWhiteSpace(elementId))
			return "Tap gesture requires an 'elementId'. Use maui_tree or maui_query to resolve the target first.";

		if (normalizedType == "pan" && string.IsNullOrEmpty(normalizedDirection) && deltaX is null && deltaY is null)
			return "Pan gesture requires either a 'direction' or an explicit 'deltaX'/'deltaY' vector.";

		if (normalizedType == "pinch" && scale is <= 0)
			return "Pinch 'scale' must be greater than 0 — use 2.0 to zoom in or 0.5 to zoom out.";

		using var agent = await session.GetAgentClientAsync(agentPort);
		var result = await agent.GestureDetailedAsync(
			normalizedType, elementId, normalizedDirection, distance, durationMs,
			scale, rotation, deltaX, deltaY, originX, originY, steps,
			captureEpoch, registryGeneration);

		var target = elementId is not null ? $" on element '{elementId}'" : " on the current page";

		if (!result.Success)
			return $"Failed to perform {normalizedType} gesture{target}. {result.Error}".TrimEnd();

		// Naming the tier matters: a "recognizer" hit proves the app's own handler ran, while
		// "native" means the platform control absorbed it — different things to assert against.
		var how = result.HandledBy switch
		{
			"action" => result.Detail ?? "handled by the DevFlow action pipeline",
			"recognizer" => $"handled by the app's MAUI gesture recognizer ({result.Detail})",
			"native" => $"injected natively on {result.Platform} ({result.Detail})",
			"scroll" => $"fell back to a scroll ({result.Detail})",
			_ => result.Detail ?? result.HandledBy ?? "handled"
		};
		return $"Performed {normalizedType} gesture{target} — {how}.";
	}

	[McpServerTool(Name = "maui_scroll"), Description("Scroll a ScrollView, CollectionView, or ListView. Supports delta-based scrolling, scrolling to an item index, or scrolling an element into view.")]
	public static async Task<string> Scroll(
		McpAgentSession session,
		[Description("Element ID of the scroll container, or element to scroll into view")] string? elementId = null,
		[Description("Horizontal scroll delta in pixels")] double? x = null,
		[Description("Vertical scroll delta in pixels")] double? y = null,
		[Description("Whether to animate the scroll (default: true)")] bool? animated = null,
		[Description("Window index for multi-window apps")] int? window = null,
		[Description("Item index to scroll to (for CollectionView/ListView)")] int? itemIndex = null,
		[Description("Group index for grouped CollectionView")] int? groupIndex = null,
		[Description("Scroll position: MakeVisible (default), Start, Center, End")] string? scrollToPosition = null,
		[Description("Agent HTTP port (optional if only one agent connected)")] int? agentPort = null,
		[Description("Capture epoch from maui_tree or maui_hittest; stale epochs are rejected")] long? captureEpoch = null,
		[Description("Native registry generation from maui_tree or maui_hittest")] long? registryGeneration = null)
	{
		using var agent = await session.GetAgentClientAsync(agentPort);
		var result = await agent.ScrollResultAsync(
			elementId,
			x ?? 0,
			y ?? 0,
			animated ?? true,
			window,
			itemIndex,
			groupIndex,
			scrollToPosition,
			captureEpoch,
			registryGeneration);
		var successMessage = elementId is not null
			? $"Scrolled element '{elementId}' successfully."
			: "Scrolled successfully.";
		return McpActionResult.RequireSuccess(
			result,
			successMessage,
			$"Failed to scroll element '{elementId}'. Element may not be a ScrollView.");
	}
}
