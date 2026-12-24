#nullable enable
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Platform;

namespace Microsoft.Maui.Platforms.Windows.WPF;

/// <summary>
/// WPF dialog implementation used by the typed MAUI 11 subscription and the
/// isolated MAUI 10 compatibility proxy.
/// </summary>
public static class WPFDialogService
{
	public static void Register(IServiceCollection services)
	{
#if !NET10_0
		services.TryAddSingleton<IAlertManagerSubscription, WPFAlertManagerSubscription>();
#endif
	}

	public static Task<bool> ShowAlertAsync(Page? sender, AlertArguments arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		var owner = GetOwner(sender);
		var dialog = CreateDialog(owner, arguments.Title, 300, 500);
		dialog.FlowDirection = arguments.FlowDirection == FlowDirection.RightToLeft
			? System.Windows.FlowDirection.RightToLeft
			: System.Windows.FlowDirection.LeftToRight;

		var panel = new System.Windows.Controls.Grid { Margin = new System.Windows.Thickness(16) };
		panel.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = System.Windows.GridLength.Auto });
		panel.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = System.Windows.GridLength.Auto });
		panel.Children.Add(new System.Windows.Controls.ScrollViewer
		{
			MaxHeight = System.Windows.SystemParameters.WorkArea.Height / 2,
			VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
			HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
			Margin = new System.Windows.Thickness(0, 0, 0, 12),
			Content = new System.Windows.Controls.TextBlock
			{
				Text = arguments.Message ?? string.Empty,
				TextWrapping = System.Windows.TextWrapping.Wrap,
				FontSize = 14,
			},
		});

		var buttons = new System.Windows.Controls.WrapPanel
		{
			HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
		};
		if (arguments.Accept != null)
		{
			var accept = CreateAlertButton(arguments.Accept);
			accept.IsDefault = arguments.Cancel == null;
			accept.Click += (_, _) => dialog.DialogResult = true;
			buttons.Children.Add(accept);
		}
		if (arguments.Cancel != null)
		{
			var cancel = CreateAlertButton(arguments.Cancel);
			cancel.IsCancel = true;
			cancel.IsDefault = true;
			cancel.Click += (_, _) => dialog.DialogResult = false;
			buttons.Children.Add(cancel);
		}

		System.Windows.Controls.Grid.SetRow(buttons, 1);
		panel.Children.Add(buttons);
		dialog.Content = panel;
		return Task.FromResult(dialog.ShowDialog() == true);
	}

	public static Task<string> ShowPromptAsync(Page? sender, PromptArguments arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		string? result = null;
		var dialog = CreatePromptDialog(GetOwner(sender), arguments, value => result = value);
		dialog.ShowDialog();
		return Task.FromResult(result!);
	}

	internal static System.Windows.Window CreatePromptDialog(System.Windows.Window? owner, PromptArguments arguments, Action<string> accepted)
	{
		var dialog = CreateDialog(owner, arguments.Title, 350, double.PositiveInfinity);
		var panel = new System.Windows.Controls.StackPanel
		{
			Margin = new System.Windows.Thickness(16),
			MinWidth = 320,
		};
		panel.Children.Add(new System.Windows.Controls.TextBlock
		{
			Text = arguments.Message ?? string.Empty,
			FontSize = 14,
			Margin = new System.Windows.Thickness(0, 0, 0, 12),
			TextWrapping = System.Windows.TextWrapping.Wrap,
		});

		var textBox = new System.Windows.Controls.TextBox
		{
			Text = arguments.InitialValue ?? string.Empty,
			MaxLength = arguments.MaxLength > 0 ? arguments.MaxLength : int.MaxValue,
			Padding = new System.Windows.Thickness(6, 4, 6, 4),
			FontSize = 14,
		};
		panel.Children.Add(textBox);

		// Like WinUI, the prompt opens with the entry focused and its initial value selected,
		// so the user can type straight away.
		System.Windows.Input.FocusManager.SetFocusedElement(dialog, textBox);
		dialog.Loaded += (_, _) =>
		{
			textBox.Focus();
			textBox.SelectAll();
		};

		var buttonPanel = new System.Windows.Controls.StackPanel
		{
			Orientation = System.Windows.Controls.Orientation.Horizontal,
			HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
			Margin = new System.Windows.Thickness(0, 12, 0, 0),
		};
		var cancel = CreateAlertButton(arguments.Cancel);
		cancel.IsCancel = true;
		cancel.Click += (_, _) => dialog.Close();
		var accept = CreateAlertButton(arguments.Accept);
		accept.IsDefault = true;
		accept.Click += (_, _) => { accepted(textBox.Text); dialog.Close(); };
		buttonPanel.Children.Add(cancel);
		buttonPanel.Children.Add(accept);
		panel.Children.Add(buttonPanel);
		dialog.Content = panel;
		return dialog;
	}

	public static Task<string> ShowActionSheetAsync(Page? sender, ActionSheetArguments arguments)
	{
		ArgumentNullException.ThrowIfNull(arguments);
		string? result = null;
		var dialog = CreateActionSheetDialog(GetOwner(sender), arguments, value => result = value);
		dialog.ShowDialog();
		return Task.FromResult(result ?? arguments.Cancel ?? string.Empty);
	}

	internal static System.Windows.Window CreateActionSheetDialog(System.Windows.Window? owner, ActionSheetArguments arguments, Action<string> select)
	{
		var dialog = CreateDialog(owner, arguments.Title, 300, 500);
		var panel = new System.Windows.Controls.StackPanel
		{
			Margin = new System.Windows.Thickness(16),
			MinWidth = 280,
		};
		panel.Children.Add(new System.Windows.Controls.TextBlock
		{
			Text = arguments.Title ?? string.Empty,
			FontSize = 16,
			FontWeight = System.Windows.FontWeights.SemiBold,
			Margin = new System.Windows.Thickness(0, 0, 0, 12),
			// The dialog is capped at 500 wide; wrap long titles instead of clipping them.
			TextWrapping = System.Windows.TextWrapping.Wrap,
		});

		foreach (var option in (arguments.Buttons ?? Enumerable.Empty<string>()).Where(static option => option != null))
			AddActionButton(panel, dialog, option!, select);
		if (arguments.Destruction != null)
		{
			var destructive = AddActionButton(panel, dialog, arguments.Destruction, select);
			destructive.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Red);
		}
		if (arguments.Cancel != null)
		{
			var cancel = AddActionButton(panel, dialog, arguments.Cancel, select);
			cancel.IsCancel = true;
			cancel.Margin = new System.Windows.Thickness(0, 8, 0, 0);
		}
		dialog.Content = panel;
		return dialog;
	}

	static System.Windows.Window? GetOwner(Page? sender)
	{
		var owner = sender?.Window?.Handler?.PlatformView as System.Windows.Window
			?? System.Windows.Application.Current?.MainWindow;
		if (owner != null && (!owner.CheckAccess()
			|| new System.Windows.Interop.WindowInteropHelper(owner).Handle == IntPtr.Zero))
			return null;
		return owner;
	}

	static System.Windows.Window CreateDialog(System.Windows.Window? owner, string? title, double minWidth, double maxWidth)
	{
		var dialog = new System.Windows.Window
		{
			Title = title ?? string.Empty,
			SizeToContent = System.Windows.SizeToContent.WidthAndHeight,
			WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
			Owner = owner,
			ResizeMode = System.Windows.ResizeMode.NoResize,
			ShowInTaskbar = false,
			MinWidth = minWidth,
		};
		if (!double.IsPositiveInfinity(maxWidth))
			dialog.MaxWidth = maxWidth;
		return dialog;
	}

	static System.Windows.Controls.Button CreateAlertButton(string? text) => new()
	{
		Content = new System.Windows.Controls.TextBlock { Text = text ?? string.Empty },
		Padding = new System.Windows.Thickness(16, 6, 16, 6),
		Margin = new System.Windows.Thickness(4, 0, 0, 0),
		MinWidth = 80,
	};

	static System.Windows.Controls.Button AddActionButton(
		System.Windows.Controls.Panel panel,
		System.Windows.Window dialog,
		string text,
		Action<string> select)
	{
		var button = new System.Windows.Controls.Button
		{
			Content = text,
			HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
			HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
			Padding = new System.Windows.Thickness(12, 8, 12, 8),
			Margin = new System.Windows.Thickness(0, 2, 0, 2),
			FontSize = 14,
		};
		button.Click += (_, _) => { select(text); dialog.Close(); };
		panel.Children.Add(button);
		return button;
	}
}

#if !NET10_0
sealed class WPFAlertManagerSubscription : IAlertManagerSubscription
{
	public async void OnAlertRequested(Page sender, AlertArguments arguments)
	{
		try
		{
			arguments.SetResult(await WPFDialogService.ShowAlertAsync(sender, arguments));
		}
		catch (Exception exception)
		{
			arguments.Result.TrySetException(exception);
		}
	}

	public async void OnActionSheetRequested(Page sender, ActionSheetArguments arguments)
	{
		try
		{
			arguments.SetResult(await WPFDialogService.ShowActionSheetAsync(sender, arguments));
		}
		catch (Exception exception)
		{
			arguments.Result.TrySetException(exception);
		}
	}

	public async void OnPromptRequested(Page sender, PromptArguments arguments)
	{
		try
		{
			arguments.SetResult(await WPFDialogService.ShowPromptAsync(sender, arguments));
		}
		catch (Exception exception)
		{
			arguments.Result.TrySetException(exception);
		}
	}

	[Obsolete("Page busy notifications are obsolete and have no replacement.")]
	public void OnPageBusy(Page sender, bool enabled)
	{
	}
}
#endif
