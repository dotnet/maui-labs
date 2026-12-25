#nullable enable

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WTextBox = System.Windows.Controls.TextBox;
using WPasswordBox = System.Windows.Controls.PasswordBox;
using WTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WColor = System.Windows.Media.Color;
using WBrush = System.Windows.Media.SolidColorBrush;

namespace Microsoft.Maui.Handlers.WPF
{
	public partial class EntryHandler : WPFViewHandler<IEntry, WTextBox>
	{
		WPasswordBox? _passwordBox;
		System.Windows.Controls.ControlTemplate? _passwordTemplate;
		TextBlock? _placeholderBlock;
		PlaceholderAdorner? _placeholderAdorner;
		FrameworkElement? _placeholderPending;

		// WinUI's TextBox theme (TextControlThemeMinHeight) keeps text inputs at least 32px tall;
		// WPF's TextBox is only as tall as one line of text.
		internal const double TextControlMinHeight = 32;

		protected override WTextBox CreatePlatformView() => new WTextBox
		{
			MinHeight = TextControlMinHeight,
			VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
		};

		protected override void ConnectHandler(WTextBox platformView)
		{
			base.ConnectHandler(platformView);
			platformView.TextChanged += OnTextChanged;
			platformView.KeyUp += OnKeyUp;
			platformView.SelectionChanged += OnSelectionChanged;
			platformView.GotFocus += OnFocusChanged;
			platformView.LostFocus += OnFocusChanged;
		}

		protected override void DisconnectHandler(WTextBox platformView)
		{
			platformView.TextChanged -= OnTextChanged;
			platformView.KeyUp -= OnKeyUp;
			platformView.SelectionChanged -= OnSelectionChanged;
			platformView.GotFocus -= OnFocusChanged;
			platformView.LostFocus -= OnFocusChanged;

			if (_passwordBox != null)
			{
				_passwordBox.PasswordChanged -= OnPasswordChanged;
				Microsoft.Maui.Platforms.Windows.WPF.FocusTracker.Unregister(_passwordBox, this);
				// Tearing down is not leaving password mode: the retired TextBox must not get the text.
				HidePasswordBox(platformView, teardown: true);
				// Discard it so a later connection builds a fresh one rather than reviving this one.
				_passwordTemplate = null;
				_passwordBox = null;
			}

			DetachPlaceholder();

			base.DisconnectHandler(platformView);
		}

		/// <summary>
		/// Shows the PasswordBox in place of the text editor by making it the TextBox's template
		/// content, so it is measured, arranged and hit-tested as the Entry's platform view.
		/// </summary>
		void ShowPasswordBox()
		{
			if (_passwordBox == null)
				return;

			var platformView = PlatformView;
			if (!_hostingPassword)
			{
				// Keep any app-provided values so plain-text mode gets them back.
				_savedTemplate = platformView.ReadLocalValue(System.Windows.Controls.Control.TemplateProperty);
				_savedFocusable = platformView.ReadLocalValue(UIElement.FocusableProperty);
				_savedIsTabStop = platformView.ReadLocalValue(System.Windows.Controls.Control.IsTabStopProperty);
				_hostingPassword = true;
			}

			var hadFocus = platformView.IsKeyboardFocusWithin;

			if (_passwordTemplate == null)
			{
				var presenter = new System.Windows.FrameworkElementFactory(typeof(System.Windows.Controls.ContentPresenter), PasswordHostName);
				_passwordTemplate = new System.Windows.Controls.ControlTemplate(typeof(WTextBox)) { VisualTree = presenter };
				_passwordTemplate.Seal();
			}

			platformView.Template = _passwordTemplate;
			platformView.ApplyTemplate();
			if (FindPasswordHost(platformView) is { } host && !ReferenceEquals(host.Content, _passwordBox))
			{
				host.Content = _passwordBox;
				host.ApplyTemplate();
			}

			// The hidden TextBox must not expose the plain text (e.g. through its automation peer).
			platformView.Text = string.Empty;
			if (hadFocus && !_passwordBox.IsKeyboardFocusWithin)
			{
				platformView.UpdateLayout();
				_passwordBox.Focus();
			}

			// The TextBox only hosts the PasswordBox now; keyboard focus belongs to the PasswordBox.
			platformView.Focusable = false;
			platformView.IsTabStop = false;
		}

		bool _hostingPassword;
		object? _savedTemplate;
		object? _savedFocusable;
		object? _savedIsTabStop;

		static void Restore(DependencyObject target, DependencyProperty property, object? value)
		{
			if (value == null || value == DependencyProperty.UnsetValue)
				target.ClearValue(property);
			else if (value is System.Windows.Data.BindingExpressionBase expression)
				// A detached expression cannot be set again; rebind from its binding.
				System.Windows.Data.BindingOperations.SetBinding(target, property, expression.ParentBindingBase);
			else
				target.SetValue(property, value);
		}

		const string PasswordHostName = "PART_MauiPasswordHost";

		// The applied template's root is the host. Avoids FrameworkTemplate.FindName, which throws
		// when the template is set but not applied yet, or was replaced by the app.
		System.Windows.Controls.ContentPresenter? FindPasswordHost(WTextBox platformView) =>
			_passwordTemplate != null && ReferenceEquals(platformView.Template, _passwordTemplate) &&
			VisualTreeHelper.GetChildrenCount(platformView) == 1 &&
			VisualTreeHelper.GetChild(platformView, 0) is System.Windows.Controls.ContentPresenter host &&
			ReferenceEquals(host.TemplatedParent, platformView)
				? host
				: null;

		void HidePasswordBox(WTextBox platformView, bool teardown = false)
		{
			if (!_hostingPassword)
				return;

			var hadFocus = !teardown && _passwordBox?.IsKeyboardFocusWithin == true;
			platformView.Text = teardown ? string.Empty : VirtualView?.Text ?? _passwordBox?.Password ?? string.Empty;
			_hostingPassword = false;
			Restore(platformView, UIElement.FocusableProperty, _savedFocusable);
			Restore(platformView, System.Windows.Controls.Control.IsTabStopProperty, _savedIsTabStop);
			// Move keyboard focus before the PasswordBox leaves the tree so the Entry stays focused.
			if (hadFocus)
			{
				platformView.Focus();
				platformView.CaretIndex = platformView.Text.Length;
			}

			if (FindPasswordHost(platformView) is { } host)
				host.Content = null;
			Restore(platformView, System.Windows.Controls.Control.TemplateProperty, _savedTemplate);
			_savedTemplate = _savedFocusable = _savedIsTabStop = null;
		}

		void OnTextChanged(object sender, WTextChangedEventArgs e)
		{
			if (VirtualView == null || _hostingPassword) return;
			// Skip echoes of the virtual view's own value: MAUI queues nested Text sets, so echoing
			// a stale value back while a TextChanged handler rewrites Text would ping-pong forever.
			if (!string.Equals(VirtualView.Text ?? string.Empty, PlatformView.Text, StringComparison.Ordinal))
				VirtualView.Text = PlatformView.Text;
			UpdatePlaceholderVisibility();
		}

		void OnKeyUp(object sender, KeyEventArgs e)
		{
			// Also receives Enter bubbling from the hosted PasswordBox, which has no handler of its own.
			if (e.Key == Key.Enter && VirtualView is Microsoft.Maui.Controls.Entry entry)
			{
				try
				{
					entry.SendCompleted();
				}
				catch { }
			}
		}

		void OnSelectionChanged(object sender, RoutedEventArgs e)
		{
			if (!_hostingPassword && VirtualView is ITextInput textInput)
			{
				textInput.CursorPosition = PlatformView.CaretIndex;
				textInput.SelectionLength = PlatformView.SelectionLength;
			}
		}

		void OnFocusChanged(object sender, RoutedEventArgs e)
		{
			// IsFocused is maintained by FocusTracker; only the placeholder depends on focus here.
			// The event route outlives a disconnect made from a Focused/Unfocused handler.
			if (((IElementHandler)this).PlatformView == null)
				return;
			UpdatePlaceholderVisibility();
		}

		void OnPasswordChanged(object sender, RoutedEventArgs e)
		{
			if (VirtualView == null || _passwordBox == null) return;
			// PasswordBox has no IsReadOnly; undo any user edit (typing, paste, cut, delete).
			if (VirtualView.IsReadOnly && !string.Equals(VirtualView.Text ?? string.Empty, _passwordBox.Password, StringComparison.Ordinal))
			{
				_passwordBox.Password = VirtualView.Text ?? string.Empty;
				return;
			}
			if (!string.Equals(VirtualView.Text ?? string.Empty, _passwordBox.Password, StringComparison.Ordinal))
				VirtualView.Text = _passwordBox.Password;
			UpdatePlaceholderVisibility();
		}

		// The PasswordBox carries the hint only while it is hosted in the TextBox's template.
		WPasswordBox? ActivePasswordBox => _hostingPassword ? _passwordBox : null;

		void UpdatePlaceholderVisibility()
		{
			if (_placeholderBlock == null) return;
			var password = ActivePasswordBox;
			var empty = password != null ? password.Password.Length == 0 : string.IsNullOrEmpty(PlatformView.Text);
			var focused = password != null ? password.IsFocused : PlatformView.IsFocused;
			_placeholderBlock.Visibility = empty && !focused
				? System.Windows.Visibility.Visible
				: System.Windows.Visibility.Collapsed;
		}

		void AttachPlaceholder()
		{
			if (_placeholderBlock == null) return;
			FrameworkElement target = (FrameworkElement?)ActivePasswordBox ?? PlatformView;
			if (!ReferenceEquals(_placeholderAdorner?.AdornedElement, target))
			{
				DetachPlaceholder();
				var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(target);
				if (layer == null)
				{
					// Adorner layer not available yet; defer until Loaded
					_placeholderPending = target;
					target.Loaded += OnPlaceholderTargetLoaded;
				}
				else
				{
					_placeholderAdorner = new PlaceholderAdorner(target, _placeholderBlock);
					layer.Add(_placeholderAdorner);
				}
			}
			UpdatePlaceholderVisibility();
		}

		void DetachPlaceholder()
		{
			if (_placeholderPending != null)
			{
				_placeholderPending.Loaded -= OnPlaceholderTargetLoaded;
				_placeholderPending = null;
			}
			if (_placeholderAdorner != null)
			{
				(System.Windows.Media.VisualTreeHelper.GetParent(_placeholderAdorner) as System.Windows.Documents.AdornerLayer)?.Remove(_placeholderAdorner);
				_placeholderAdorner.Detach();
				_placeholderAdorner = null;
			}
		}

		void OnPlaceholderTargetLoaded(object sender, RoutedEventArgs e)
		{
			((FrameworkElement)sender).Loaded -= OnPlaceholderTargetLoaded;
			if (ReferenceEquals(_placeholderPending, sender))
			{
				_placeholderPending = null;
				AttachPlaceholder();
			}
		}

		void EnsurePlaceholderBlock()
		{
			if (_placeholderBlock != null) return;

			_placeholderBlock = new TextBlock
			{
				IsHitTestVisible = false,
				Foreground = new WBrush(WColor.FromRgb(160, 160, 160)),
				VerticalAlignment = System.Windows.VerticalAlignment.Center,
				Margin = new System.Windows.Thickness(4, 0, 0, 0),
			};
			AttachPlaceholder();
		}

		static WBrush? ToBrush(Graphics.Color? color)
		{
			if (color == null) return null;
			return new WBrush(WColor.FromArgb(
				(byte)(color.Alpha * 255), (byte)(color.Red * 255),
				(byte)(color.Green * 255), (byte)(color.Blue * 255)));
		}

		public static void MapFocus(EntryHandler handler, IEntry entry, object? args)
		{
			if (args is not FocusRequest request)
				return;

			if (entry.IsFocused)
			{
				request.TrySetResult(true);
				return;
			}

			DependencyObject? target = entry.IsPassword ? handler._passwordBox : handler.PlatformView;
			request.TrySetResult(Microsoft.Maui.Platforms.Windows.WPF.FocusTracker.Focus(entry, target));
		}

		public static void MapIsEnabled(EntryHandler handler, IEntry entry)
		{
			handler.PlatformView.IsEnabled = entry.IsEnabled;
			if (handler._passwordBox != null)
				handler._passwordBox.IsEnabled = entry.IsEnabled;
		}

		public static void MapText(EntryHandler handler, IEntry entry)
		{
			if (entry.IsPassword && handler._passwordBox != null)
			{
				if (handler._passwordBox.Password != entry.Text)
					handler._passwordBox.Password = entry.Text;
			}
			else
			{
				if (handler.PlatformView.Text != entry.Text)
					handler.PlatformView.Text = entry.Text;
			}
		}

		public static void MapTextColor(EntryHandler handler, IEntry entry)
		{
			var brush = ToBrush(entry.TextColor);
			if (brush != null)
			{
				handler.PlatformView.Foreground = brush;
				if (handler._passwordBox != null)
					handler._passwordBox.Foreground = brush;
			}
		}

		public static void MapFont(EntryHandler handler, IEntry entry)
		{
			var font = entry.Font;

			if (font.Size > 0)
			{
				handler.PlatformView.FontSize = font.Size;
				if (handler._passwordBox != null)
					handler._passwordBox.FontSize = font.Size;
			}

			var weight = font.Weight >= FontWeight.Bold
				? System.Windows.FontWeights.Bold
				: System.Windows.FontWeights.Normal;
			handler.PlatformView.FontWeight = weight;
			if (handler._passwordBox != null)
				handler._passwordBox.FontWeight = weight;

			var style = (font.Slant == FontSlant.Italic || font.Slant == FontSlant.Oblique)
					? FontStyles.Italic
					: FontStyles.Normal;
			handler.PlatformView.FontStyle = style;
			if (handler._passwordBox != null)
				handler._passwordBox.FontStyle = style;

			Microsoft.Maui.Platforms.Windows.WPF.WPFFontManager.ApplyFontFamily(handler.PlatformView, font, handler.MauiContext);
			if (handler._passwordBox != null)
				Microsoft.Maui.Platforms.Windows.WPF.WPFFontManager.ApplyFontFamily(handler._passwordBox, font, handler.MauiContext);
		}

		public static void MapPlaceholder(EntryHandler handler, IEntry entry)
		{
			handler.EnsurePlaceholderBlock();
			if (handler._placeholderBlock != null)
			{
				handler._placeholderBlock.Text = entry.Placeholder ?? string.Empty;
				handler.UpdatePlaceholderVisibility();
			}
		}

		public static void MapPlaceholderColor(EntryHandler handler, IEntry entry)
		{
			if (handler._placeholderBlock != null && entry.PlaceholderColor != null)
			{
				var brush = ToBrush(entry.PlaceholderColor);
				if (brush != null)
					handler._placeholderBlock.Foreground = brush;
			}
		}

		public static void MapIsPassword(EntryHandler handler, IEntry entry)
		{
			if (entry.IsPassword)
			{
				if (handler._passwordBox == null)
				{
					// The hosting TextBox's MinHeight sizes the PasswordBox; only center its text to match.
					handler._passwordBox = new WPasswordBox
					{
						VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
					};
					// KeyUp and GotFocus/LostFocus bubble to the hosting TextBox's handlers.
					handler._passwordBox.PasswordChanged += handler.OnPasswordChanged;
					// It lives in the TextBox's template, but register it directly so focus on it
					// resolves to this Entry even while the template is being swapped.
					Microsoft.Maui.Platforms.Windows.WPF.FocusTracker.Register(handler._passwordBox, handler);
					MapFont(handler, entry);
					MapTextColor(handler, entry);
					MapMaxLength(handler, entry);
					MapBackground(handler, entry);
				}

				handler._passwordBox.Password = entry.Text ?? string.Empty;
				handler.ShowPasswordBox();
			}
			else
			{
				handler.HidePasswordBox(handler.PlatformView);
			}
			handler.AttachPlaceholder();
			MapIsEnabled(handler, entry);
		}

		public static void MapIsReadOnly(EntryHandler handler, IEntry entry)
		{
			handler.PlatformView.IsReadOnly = entry.IsReadOnly;
		}

		public static void MapMaxLength(EntryHandler handler, IEntry entry)
		{
			handler.PlatformView.MaxLength = entry.MaxLength;
			if (handler._passwordBox != null)
				handler._passwordBox.MaxLength = entry.MaxLength;
		}

		public static void MapHorizontalTextAlignment(EntryHandler handler, IEntry entry)
		{
			handler.PlatformView.TextAlignment = entry.HorizontalTextAlignment switch
			{
				TextAlignment.Center => System.Windows.TextAlignment.Center,
				TextAlignment.End => System.Windows.TextAlignment.Right,
				_ => System.Windows.TextAlignment.Left,
			};
		}

		public static void MapCursorPosition(EntryHandler handler, IEntry entry)
		{
			if (entry is ITextInput textInput && handler.PlatformView.CaretIndex != textInput.CursorPosition)
				handler.PlatformView.CaretIndex = textInput.CursorPosition;
		}

		public static void MapSelectionLength(EntryHandler handler, IEntry entry)
		{
			if (entry is ITextInput textInput && handler.PlatformView.SelectionLength != textInput.SelectionLength)
				handler.PlatformView.Select(handler.PlatformView.CaretIndex, textInput.SelectionLength);
		}

		public static void MapReturnType(EntryHandler handler, IEntry entry)
		{
			// WPF TextBox doesn't have a ReturnType concept.
		}

		public static void MapClearButtonVisibility(EntryHandler handler, IEntry entry)
		{
			// WPF TextBox doesn't have a built-in clear button.
		}

		public static void MapIsTextPredictionEnabled(EntryHandler handler, IEntry entry)
		{
			handler.PlatformView.AutoWordSelection = entry.IsTextPredictionEnabled;
		}

		public static void MapKeyboard(EntryHandler handler, IEntry entry)
		{
			// WPF desktop doesn't use software keyboards.
		}

		public static void MapCharacterSpacing(EntryHandler handler, IEntry entry)
		{
			// WPF TextBox doesn't have a direct CharacterSpacing property.
		}

		public static void MapBackground(EntryHandler handler, IEntry entry)
		{
			if (entry.Background is SolidPaint solidPaint)
			{
				var brush = ToBrush(solidPaint.Color);
				if (brush != null)
				{
					handler.PlatformView.Background = brush;
					if (handler._passwordBox != null)
						handler._passwordBox.Background = brush;
				}
			}
		}
	}

	/// <summary>
	/// WPF Adorner that overlays a placeholder TextBlock on a TextBox.
	/// </summary>
	public class PlaceholderAdorner : System.Windows.Documents.Adorner
	{
		readonly TextBlock _placeholder;

		public PlaceholderAdorner(UIElement adornedElement, TextBlock placeholder)
			: base(adornedElement)
		{
			_placeholder = placeholder;
			IsHitTestVisible = false;
			AddVisualChild(_placeholder);
			// The adorner layer sits above the box, so a box hidden by an ancestor would still show its hint.
			UpdateVisibility();
			adornedElement.IsVisibleChanged += OnAdornedVisibleChanged;
		}

		/// <summary>Releases the placeholder so another adorner can host it.</summary>
		public void Detach()
		{
			AdornedElement.IsVisibleChanged -= OnAdornedVisibleChanged;
			RemoveVisualChild(_placeholder);
		}

		void OnAdornedVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateVisibility();

		void UpdateVisibility()
			=> Visibility = AdornedElement.IsVisible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

		protected override int VisualChildrenCount => 1;
		protected override System.Windows.Media.Visual GetVisualChild(int index) => _placeholder;

		protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
		{
			_placeholder.Arrange(new System.Windows.Rect(new System.Windows.Point(4, 0), finalSize));
			return finalSize;
		}
	}
}
