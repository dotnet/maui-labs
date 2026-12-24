using System.Runtime.CompilerServices;
using AppKit;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

internal static class ShellSidebarChromeRefresh
{
	static readonly ConditionalWeakTable<Shell, Action> _callbacks = new();

	internal static void Register(Shell shell, Action callback)
	{
		_callbacks.Remove(shell);
		_callbacks.Add(shell, callback);
	}

	internal static void Unregister(Shell shell, object owner)
	{
		if (_callbacks.TryGetValue(shell, out var callback) && ReferenceEquals(callback.Target, owner))
			_callbacks.Remove(shell);
	}

	internal static void Request(Shell? shell)
	{
		if (shell != null && _callbacks.TryGetValue(shell, out var callback))
			NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
			{
				if (_callbacks.TryGetValue(shell, out var current) &&
					ReferenceEquals(current, callback) && ReferenceEquals(shell.Handler, callback.Target))
					callback();
			});
	}
}
