using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Maps MenuFlyoutItem.KeyboardAccelerators to GTK shortcuts, and to the accelerator label GTK shows in menus.
/// </summary>
internal static class GtkKeyboardAccelerators
{
	const uint VoidSymbol = 0xffffff;

	// Names MAUI apps use for keys (WinUI VirtualKey spelling) that GDK spells differently.
	static readonly Dictionary<string, string> KeyNames = new(StringComparer.OrdinalIgnoreCase)
	{
		["Enter"] = "Return",
		["Esc"] = "Escape",
		["Space"] = "space",
		["Spacebar"] = "space",
		["Back"] = "BackSpace",
		["PageUp"] = "Page_Up",
		["PageDown"] = "Page_Down",
	};

	internal readonly record struct Accelerator(uint Keyval, Gdk.ModifierType Modifiers)
	{
		public string Name => Gtk.Functions.AcceleratorName(Keyval, Modifiers);
	}

	/// <summary>
	/// The item's accelerators GTK can express. Cmd is a Mac-only modifier, so such an accelerator is left out
	/// rather than becoming a bare key that would fire while typing.
	/// </summary>
	internal static IReadOnlyList<Accelerator> Resolve(MenuFlyoutItem item)
	{
		var result = new List<Accelerator>();
		foreach (var accelerator in item.KeyboardAccelerators)
		{
			var keyval = accelerator.Modifiers.HasFlag(KeyboardAcceleratorModifiers.Cmd) ? 0u : ToKeyval(accelerator.Key);
			if (keyval != 0)
				result.Add(new Accelerator(keyval, ToModifiers(accelerator.Modifiers)));
		}
		return result;
	}

	/// <summary>
	/// Makes the menu entry show its first accelerator, like Ctrl+Shift+D. An entry without one gets an empty
	/// label: GTK reuses the widget when a model is replaced and keeps the old label if the attribute is missing.
	/// </summary>
	internal static void SetLabel(Gio.MenuItem entry, IReadOnlyList<Accelerator> accelerators)
	{
		entry.SetAttributeValue("accel", GLib.Variant.NewString(accelerators.Count > 0 ? accelerators[0].Name : ""));
	}

	internal static void AddShortcuts(Gtk.ShortcutController controller, string action, IReadOnlyList<Accelerator> accelerators)
	{
		foreach (var accelerator in accelerators)
			controller.AddShortcut(Gtk.Shortcut.New(Gtk.KeyvalTrigger.New(accelerator.Keyval, accelerator.Modifiers), Gtk.NamedAction.New(action)));
	}

	static Gdk.ModifierType ToModifiers(KeyboardAcceleratorModifiers modifiers)
	{
		Gdk.ModifierType result = 0;
		if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Ctrl))
			result |= Gdk.ModifierType.ControlMask;
		if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Shift))
			result |= Gdk.ModifierType.ShiftMask;
		if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Alt))
			result |= Gdk.ModifierType.AltMask;
		if (modifiers.HasFlag(KeyboardAcceleratorModifiers.Windows))
			result |= Gdk.ModifierType.SuperMask;
		return result;
	}

	static uint ToKeyval(string? key)
	{
		if (string.IsNullOrEmpty(key))
			return 0;
		// GTK matches letters by their lowercase keyval; Shift is a modifier.
		if (key.Length == 1)
			return Gdk.Functions.UnicodeToKeyval(char.ToLowerInvariant(key[0]));

		var name = KeyNames.GetValueOrDefault(key, key);
		var keyval = Gdk.Functions.KeyvalFromName(name);
		if (keyval == VoidSymbol)
			keyval = Gdk.Functions.KeyvalFromName(char.ToUpperInvariant(name[0]) + name[1..]);
		return keyval == VoidSymbol ? 0 : keyval;
	}
}
