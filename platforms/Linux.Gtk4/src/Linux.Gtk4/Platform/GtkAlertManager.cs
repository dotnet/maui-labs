#if NET11_0_OR_GREATER
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Platform;

namespace Microsoft.Maui.Platforms.Linux.Gtk4.Platform;

/// <summary>
/// Handles MAUI alerts, action sheets, and prompts using GTK4 modal windows.
/// </summary>
public sealed class GtkAlertManager : IAlertManagerSubscription
{
	public static void Register(IServiceCollection services)
	{
		services.AddSingleton<IAlertManagerSubscription, GtkAlertManager>();
	}

	public void OnAlertRequested(Page sender, AlertArguments arguments)
	{
		GLib.Functions.IdleAdd(0, () =>
		{
			var gtkWindow = GetGtkWindow(sender);
			if (gtkWindow is null)
			{
				arguments.SetResult(false);
				return false;
			}

			var (dialog, box) = CreateDialogWindow(
				gtkWindow,
				arguments.Title ?? "Alert",
				arguments.Message ?? string.Empty);
			var dismiss = GtkDialogResponse.CompleteOnClose(dialog, false, arguments.SetResult);

			var buttonBox = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
			buttonBox.SetHalign(Gtk.Align.End);

			if (!string.IsNullOrEmpty(arguments.Accept))
			{
				var acceptButton = Gtk.Button.NewWithLabel(arguments.Accept);
				acceptButton.OnClicked += (_, _) => dismiss(true);
				buttonBox.Append(acceptButton);
			}

			if (!string.IsNullOrEmpty(arguments.Cancel))
			{
				var cancelButton = Gtk.Button.NewWithLabel(arguments.Cancel);
				cancelButton.OnClicked += (_, _) => dismiss(false);
				buttonBox.Append(cancelButton);
			}

			if (string.IsNullOrEmpty(arguments.Accept) && string.IsNullOrEmpty(arguments.Cancel))
			{
				var okButton = Gtk.Button.NewWithLabel("OK");
				okButton.OnClicked += (_, _) => dismiss(false);
				buttonBox.Append(okButton);
			}

			box.Append(buttonBox);
			dialog.Present();
			return false;
		});
	}

	public void OnActionSheetRequested(Page sender, ActionSheetArguments arguments)
	{
		GLib.Functions.IdleAdd(0, () =>
		{
			var cancel = arguments.Cancel ?? "Cancel";
			var gtkWindow = GetGtkWindow(sender);
			if (gtkWindow is null)
			{
				arguments.SetResult(cancel);
				return false;
			}

			var (dialog, box) = CreateDialogWindow(
				gtkWindow,
				arguments.Title ?? string.Empty,
				message: null);
			var dismiss = GtkDialogResponse.CompleteOnClose(dialog, cancel, arguments.SetResult);

			foreach (var buttonText in arguments.Buttons ?? [])
			{
				var button = Gtk.Button.NewWithLabel(buttonText);
				button.OnClicked += (_, _) => dismiss(buttonText);
				box.Append(button);
			}

			if (!string.IsNullOrEmpty(arguments.Destruction))
			{
				var destructionButton = Gtk.Button.NewWithLabel(arguments.Destruction);
				destructionButton.AddCssClass("destructive-action");
				destructionButton.OnClicked += (_, _) => dismiss(arguments.Destruction);
				box.Append(destructionButton);
			}

			var cancelButton = Gtk.Button.NewWithLabel(cancel);
			cancelButton.OnClicked += (_, _) => dismiss(cancel);
			box.Append(cancelButton);

			dialog.Present();
			return false;
		});
	}

	public void OnPromptRequested(Page sender, PromptArguments arguments)
	{
		GLib.Functions.IdleAdd(0, () =>
		{
			var gtkWindow = GetGtkWindow(sender);
			if (gtkWindow is null)
			{
				arguments.SetResult(null!);
				return false;
			}

			var (dialog, box) = CreateDialogWindow(
				gtkWindow,
				arguments.Title ?? "Prompt",
				arguments.Message ?? string.Empty);
			var dismiss = GtkDialogResponse.CompleteOnClose<string?>(dialog, null, value => arguments.SetResult(value!));

			var entry = Gtk.Entry.New();
			if (!string.IsNullOrEmpty(arguments.Placeholder))
				entry.SetPlaceholderText(arguments.Placeholder);
			if (!string.IsNullOrEmpty(arguments.InitialValue))
				entry.GetBuffer().SetText(arguments.InitialValue, arguments.InitialValue.Length);
			if (arguments.MaxLength >= 0)
				entry.SetMaxLength(arguments.MaxLength);
			box.Append(entry);

			var buttonBox = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
			buttonBox.SetHalign(Gtk.Align.End);

			var cancelButton = Gtk.Button.NewWithLabel(arguments.Cancel ?? "Cancel");
			var acceptButton = Gtk.Button.NewWithLabel(arguments.Accept ?? "OK");

			cancelButton.OnClicked += (_, _) => dismiss(null);
			acceptButton.OnClicked += (_, _) => dismiss(entry.GetBuffer().GetText());
			entry.OnActivate += (_, _) => dismiss(entry.GetBuffer().GetText());

			buttonBox.Append(cancelButton);
			buttonBox.Append(acceptButton);
			box.Append(buttonBox);
			dialog.Present();
			entry.GrabFocus();
			return false;
		});
	}

	static Gtk.Window? GetGtkWindow(Page page)
	{
		var window = page.GetParentWindow();
		if (window?.Handler?.PlatformView is Gtk.Window gtkWindow)
			return gtkWindow;

		return (Gtk.Application.GetDefault() as Gtk.Application)?.GetActiveWindow();
	}

	static (Gtk.Window Dialog, Gtk.Box Content) CreateDialogWindow(
		Gtk.Window parent,
		string title,
		string? message,
		int width = 400)
	{
		var dialog = Gtk.Window.New();
		dialog.SetTitle(title);
		dialog.SetModal(true);
		dialog.SetTransientFor(parent);
		dialog.SetDefaultSize(width, -1);
		dialog.SetResizable(false);

		var app = parent.GetApplication();
		if (app is not null)
			dialog.SetApplication(app);

		var box = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
		box.SetMarginTop(20);
		box.SetMarginBottom(20);
		box.SetMarginStart(20);
		box.SetMarginEnd(20);

		if (!string.IsNullOrEmpty(message))
		{
			var messageLabel = Gtk.Label.New(message);
			messageLabel.SetWrap(true);
			messageLabel.SetXalign(0);
			box.Append(messageLabel);
		}

		dialog.SetChild(box);
		return (dialog, box);
	}
}
#endif
