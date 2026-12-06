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
		TextBlock? _placeholderBlock;
		PlaceholderAdorner? _placeholderAdorner;
		FrameworkElement? _placeholderPending;

		protected override WTextBox CreatePlatformView() => new WTextBox();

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
				_passwordBox.KeyUp -= OnKeyUp;
				_passwordBox.GotFocus -= OnFocusChanged;
				_passwordBox.LostFocus -= OnFocusChanged;
			}

			DetachPlaceholder();

			base.DisconnectHandler(platformView);
		}

		void OnTextChanged(object sender, WTextChangedEventArgs e)
		{
			if (VirtualView == null) return;
			// Skip echoes of the virtual view's own value: MAUI queues nested Text sets, so echoing
			// a stale value back while a TextChanged handler rewrites Text would ping-pong forever.
			if (!string.Equals(VirtualView.Text ?? string.Empty, PlatformView.Text, StringComparison.Ordinal))
				VirtualView.Text = PlatformView.Text;
			UpdatePlaceholderVisibility();
		}

		void OnKeyUp(object sender, KeyEventArgs e)
		{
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
			if (VirtualView is ITextInput textInput)
			{
				textInput.CursorPosition = PlatformView.CaretIndex;
				textInput.SelectionLength = PlatformView.SelectionLength;
			}
		}

		void OnFocusChanged(object sender, RoutedEventArgs e)
		{
			if (VirtualView != null && sender is UIElement element)
				VirtualView.IsFocused = element.IsFocused;
			UpdatePlaceholderVisibility();
		}

		void OnPasswordChanged(object sender, RoutedEventArgs e)
		{
			if (VirtualView == null || _passwordBox == null) return;
			if (!string.Equals(VirtualView.Text ?? string.Empty, _passwordBox.Password, StringComparison.Ordinal))
				VirtualView.Text = _passwordBox.Password;
			UpdatePlaceholderVisibility();
		}

		// In password mode the PasswordBox replaces the collapsed TextBox, so it carries the hint.
		WPasswordBox? ActivePasswordBox => _passwordBox is { Visibility: System.Windows.Visibility.Visible } box ? box : null;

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

			UIElement? platformView = entry.IsPassword ? handler._passwordBox : handler.PlatformView;
			var focused = entry.IsEnabled && platformView != null && platformView.Focus();
			request.TrySetResult(focused);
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
					handler._passwordBox = new WPasswordBox();
					handler._passwordBox.PasswordChanged += handler.OnPasswordChanged;
					handler._passwordBox.KeyUp += handler.OnKeyUp;
					handler._passwordBox.GotFocus += handler.OnFocusChanged;
					handler._passwordBox.LostFocus += handler.OnFocusChanged;
					MapFont(handler, entry);
				}

				handler._passwordBox.Password = entry.Text ?? string.Empty;
				handler.PlatformView.Visibility = System.Windows.Visibility.Collapsed;

				// Insert PasswordBox as sibling
				if (handler.PlatformView.Parent is Panel parentPanel &&
					!parentPanel.Children.Contains(handler._passwordBox))
				{
					parentPanel.Children.Add(handler._passwordBox);
				}
				handler._passwordBox.Visibility = System.Windows.Visibility.Visible;
			}
			else
			{
				handler.PlatformView.Visibility = System.Windows.Visibility.Visible;
				if (handler._passwordBox != null)
					handler._passwordBox.Visibility = System.Windows.Visibility.Collapsed;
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
					handler.PlatformView.Background = brush;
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
