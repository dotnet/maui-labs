using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Windows.WPF;
using MauiGrid = Microsoft.Maui.Controls.Grid;
using WpfWindow = System.Windows.Window;
using Border = System.Windows.Controls.Border;

namespace HandlerTests;

// Issue #961 rows 6–7 (D12–D15): gesture behaviour must match WinUI on both target frameworks.
[Collection("Layout handlers")]
public class GestureParityTests
{
	[Theory]
	[InlineData(MouseButton.Left, "primary")]
	[InlineData(MouseButton.Right, "secondary")]
	public void Click_InvokesOnlyTheTapRecognizerForThatButton(MouseButton button, string expected)
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<string>();
			var view = new MauiGrid();
			var primary = new TapGestureRecognizer { Buttons = ButtonsMask.Primary };
			primary.Tapped += (_, _) => taps.Add("primary");
			var secondary = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
			secondary.Tapped += (_, _) => taps.Add("secondary");
			view.GestureRecognizers.Add(primary);
			view.GestureRecognizers.Add(secondary);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			Click(border, button);

			Assert.Equal([expected], taps);
		});
	}

	[Fact]
	public void Click_RaisesPointerPressedAndReleasedOnlyForTheRecognizerButtons()
	{
		WpfApplicationHost.Run(_ =>
		{
			var events = new List<string>();
			var view = new MauiGrid();
			var primaryOnly = new PointerGestureRecognizer();
			primaryOnly.PointerPressed += (_, _) => events.Add("primary pressed");
			primaryOnly.PointerReleased += (_, _) => events.Add("primary released");
			var both = new PointerGestureRecognizer { Buttons = ButtonsMask.Primary | ButtonsMask.Secondary };
			both.PointerPressed += (_, _) => events.Add("both pressed");
			both.PointerReleased += (_, _) => events.Add("both released");
			view.GestureRecognizers.Add(primaryOnly);
			view.GestureRecognizers.Add(both);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			Click(border, MouseButton.Left);
			Click(border, MouseButton.Right);

			// As on WinUI, a recognizer only reports the buttons in its Buttons mask (Primary by default).
			Assert.Equal(
				["primary pressed", "both pressed", "primary released", "both released", "both pressed", "both released"],
				events);
		});
	}

	[Fact]
	public void PressInsidePannableParent_DoesNotCaptureMouseSoTheChildReceivesItsRelease()
	{
		WpfApplicationHost.Run(_ =>
		{
			var parentView = new MauiGrid();
			parentView.GestureRecognizers.Add(new PanGestureRecognizer());
			var childView = new MauiGrid();
			var childTaps = 0;
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) => childTaps++;
			childView.GestureRecognizers.Add(tap);

			var child = new Border { Width = 50, Height = 50 };
			var parent = new Border { Child = child };
			var window = new WpfWindow { Content = parent, Width = 200, Height = 200, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -10000, Top = -10000 };
			using var parentManager = new WPFGesturePlatformManager(parent, parentView);
			using var childManager = new WPFGesturePlatformManager(child, childView);
			window.Show();
			try
			{
				child.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
				Assert.False(parent.IsMouseCaptured);
				Assert.Null(Mouse.Captured);
				child.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
				Assert.Equal(1, childTaps);
			}
			finally
			{
				window.Close();
			}
		});
	}

	[Fact]
	public void ExternalTextAndImageFiles_AreExposedToDropRecognizers()
	{
		WpfApplicationHost.Run(_ =>
		{
			var data = new DataObject();
			data.SetText("dragged text");
			data.SetData(DataFormats.FileDrop, new[] { @"C:\temp\notes.txt", @"C:\temp\photo.PNG" });

			var package = WPFGesturePlatformManager.FromExternalData(data);

			Assert.Equal("dragged text", package.Text);
			var image = Assert.IsType<FileImageSource>(package.Image);
			Assert.Equal(@"C:\temp\photo.PNG", image.File);
			Assert.Equal(new[] { @"C:\temp\notes.txt", @"C:\temp\photo.PNG" }, package.Properties["FileDrop"]);
		});
	}

	[Fact]
	public void TapOnNestedChild_FiresOnlyTheInnermostRecognizer()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<string>();
			var parentView = new MauiGrid();
			var parentTap = new TapGestureRecognizer();
			parentTap.Tapped += (_, _) => taps.Add("parent");
			parentView.GestureRecognizers.Add(parentTap);
			var childView = new MauiGrid();
			var childTap = new TapGestureRecognizer();
			childTap.Tapped += (_, _) => taps.Add("child");
			childView.GestureRecognizers.Add(childTap);
			var child = new Border();
			var parent = new Border { Child = child };

			using var parentManager = new WPFGesturePlatformManager(parent, parentView);
			using var childManager = new WPFGesturePlatformManager(child, childView);
			Click(child, MouseButton.Left);

			Assert.Equal(["child"], taps);
		});
	}

	[Fact]
	public void DoubleClick_FiresSingleThenDoubleTapButNeverASecondSingleTap()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<int>();
			var view = new MauiGrid();
			var single = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
			single.Tapped += (_, _) => taps.Add(1);
			var @double = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
			@double.Tapped += (_, _) => taps.Add(2);
			view.GestureRecognizers.Add(single);
			view.GestureRecognizers.Add(@double);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			Click(border, MouseButton.Left, clickCount: 1);
			Click(border, MouseButton.Left, clickCount: 2);

			Assert.Equal([1, 2], taps);
		});
	}

	[Fact]
	public void RapidClicks_AlternateSingleAndDoubleTapsAndRightClicksAreAlwaysSingleTaps()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<string>();
			var view = new MauiGrid();
			var single = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
			single.Tapped += (_, _) => taps.Add("single");
			var @double = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
			@double.Tapped += (_, _) => taps.Add("double");
			var right = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
			right.Tapped += (_, _) => taps.Add("right");
			view.GestureRecognizers.Add(single);
			view.GestureRecognizers.Add(@double);
			view.GestureRecognizers.Add(right);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			for (var count = 1; count <= 4; count++)
				Click(border, MouseButton.Left, clickCount: count);
			Click(border, MouseButton.Right, clickCount: 1);
			Click(border, MouseButton.Right, clickCount: 2);

			Assert.Equal(["single", "double", "single", "double", "right", "right"], taps);
		});
	}

	[Fact]
	public void LeftClickRightAfterARightClick_IsASingleTapNotADoubleTap()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<string>();
			var view = new MauiGrid();
			var single = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
			single.Tapped += (_, _) => taps.Add("single");
			var @double = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
			@double.Tapped += (_, _) => taps.Add("double");
			var right = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
			right.Tapped += (_, _) => taps.Add("right");
			view.GestureRecognizers.Add(single);
			view.GestureRecognizers.Add(@double);
			view.GestureRecognizers.Add(right);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			// The left click follows the right one closely, within the double-click time and area
			// (WPF restarts ClickCount when the button changes).
			Click(border, MouseButton.Right, clickCount: 1, timestamp: s_clock += 10_000);
			Click(border, MouseButton.Left, clickCount: 1, timestamp: s_clock + 50);
			Click(border, MouseButton.Left, clickCount: 2);

			Assert.Equal(["right", "single", "double"], taps);
		});
	}

	[Fact]
	public void DoubleClick_WithoutDoubleTapRecognizers_FiresTheSingleTapAgain()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = 0;
			var view = new MauiGrid();
			var single = new TapGestureRecognizer();
			single.Tapped += (_, _) => taps++;
			view.GestureRecognizers.Add(single);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			Click(border, MouseButton.Left, clickCount: 1);
			Click(border, MouseButton.Left, clickCount: 2);

			Assert.Equal(2, taps);
		});
	}

	[Fact]
	public void AllowDrop_IsOnlyEnabledWhileADropRecognizerIsAttached()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var border = new Border();

			using (var manager = new WPFGesturePlatformManager(border, view))
			{
				Assert.False(border.AllowDrop);
				var drop = new DropGestureRecognizer();
				view.GestureRecognizers.Add(drop);
				Assert.True(border.AllowDrop);
				view.GestureRecognizers.Remove(drop);
				Assert.False(border.AllowDrop);
				view.GestureRecognizers.Add(drop);
			}

			Assert.False(border.AllowDrop);
			Assert.Equal(DependencyProperty.UnsetValue, border.ReadLocalValue(UIElement.AllowDropProperty));
		});
	}

	[Fact]
	public void ChildWithOnlyATapRecognizer_KeepsInheritingAllowDropFromADropTarget()
	{
		WpfApplicationHost.Run(_ =>
		{
			var parentView = new MauiGrid { GestureRecognizers = { new DropGestureRecognizer() } };
			var childView = new MauiGrid { GestureRecognizers = { new TapGestureRecognizer() } };
			var parent = new Border();
			var child = new Border();

			// The child view is usually set up before it is parented, so it must not pin AllowDrop=false.
			using var childManager = new WPFGesturePlatformManager(child, childView);
			using var parentManager = new WPFGesturePlatformManager(parent, parentView);
			parent.Child = child;

			Assert.True(child.AllowDrop);
		});
	}

	[Fact]
	public void ClickAfterAnAbandonedPress_IsASingleTapEvenWhenWpfCountsItAsADoubleClick()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<int>();
			var view = new MauiGrid();
			var single = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
			single.Tapped += (_, _) => taps.Add(1);
			var @double = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
			@double.Tapped += (_, _) => taps.Add(2);
			view.GestureRecognizers.Add(single);
			view.GestureRecognizers.Add(@double);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			// The first press leaves the view before release, so it is not a tap.
			var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent };
			border.RaiseEvent(down);
			border.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
			border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
			Click(border, MouseButton.Left, clickCount: 2);
			Click(border, MouseButton.Left, clickCount: 3);

			Assert.Equal([1, 2], taps);
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CtrlWheel_IsOnlyConsumedWhenAPinchRecognizerHandlesIt(bool hasPinch)
	{
		WpfApplicationHost.Run(_ =>
		{
			var pinches = 0;
			var view = new MauiGrid();
			if (hasPinch)
			{
				var pinch = new PinchGestureRecognizer();
				pinch.PinchUpdated += (_, e) => { if (e.Status == GestureStatus.Running) pinches++; };
				view.GestureRecognizers.Add(pinch);
			}
			view.GestureRecognizers.Add(new TapGestureRecognizer());
			var border = new Border();
			var original = WPFGesturePlatformManager.CurrentModifiers;
			WPFGesturePlatformManager.CurrentModifiers = static () => ModifierKeys.Control;
			try
			{
				using var manager = new WPFGesturePlatformManager(border, view);
				var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = Mouse.MouseWheelEvent };
				border.RaiseEvent(wheel);

				// Without a pinch recognizer the wheel must keep bubbling, e.g. to an enclosing ScrollViewer.
				Assert.Equal(hasPinch, wheel.Handled);
				Assert.Equal(hasPinch ? 1 : 0, pinches);
			}
			finally
			{
				WPFGesturePlatformManager.CurrentModifiers = original;
			}
		});
	}

#if NET10_0
	[Fact]
	public void Net10Shims_ResolveEveryInternalGestureEntryPoint()
	{
		// MAUI 10 keeps these internal; a signature change there must fail here, not silently at runtime.
		Assert.All(GestureCompat.ResolvedMethods, Assert.NotNull);
	}

	[Fact]
	public void Net10RemappingGestures_KeepsASingleHandlerChangingSubscription()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid { GestureRecognizers = { new TapGestureRecognizer() } };
			var border = new Border();
			var field = typeof(Element).GetField(nameof(Element.HandlerChanging),
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
			int Subscribers() => (field.GetValue(view) as Delegate)?.GetInvocationList().Length ?? 0;
			var before = Subscribers();

			GestureManager.SetupGestures(border, view);
			GestureManager.SetupGestures(border, view);
			GestureManager.SetupGestures(border, view);

			Assert.Equal(before + 1, Subscribers());
			view.GestureRecognizers.Clear();
			GestureManager.SetupGestures(border, view);
			Assert.Equal(before, Subscribers());
		});
	}
#endif

	// The pointer is simulated in window coordinates and mapped into whatever element asks, so a view
	// that moves under a stationary (or moving) pointer behaves as it would with a real mouse.
	static void WithWindowPointer(Border border, Action<WpfWindow, Action<double, double>> test)
	{
		var window = new WpfWindow { Content = new Canvas { Children = { border } }, Width = 400, Height = 300, ShowActivated = false, WindowStyle = WindowStyle.None, Left = -10000, Top = -10000 };
		var pointer = new System.Windows.Point(20, 20);
		var original = WPFGesturePlatformManager.PointerPosition;
		var originalButtons = WPFGesturePlatformManager.ButtonState;
		WPFGesturePlatformManager.ButtonState = (_, _) => MouseButtonState.Pressed;
		WPFGesturePlatformManager.PointerPosition = (_, relativeTo) =>
			ReferenceEquals(relativeTo, window) ? pointer : window.TranslatePoint(pointer, (UIElement)relativeTo);
		window.Show();
		try
		{
			test(window, (x, y) => pointer = new System.Windows.Point(x, y));
		}
		finally
		{
			WPFGesturePlatformManager.PointerPosition = original;
			WPFGesturePlatformManager.ButtonState = originalButtons;
			window.Close();
		}
	}

	[Fact]
	public void PanThatTranslatesItsOwnView_ReportsTotalsFromThePointerNotTheMovedView()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var border = new Border { Width = 100, Height = 100 };
			var totals = new List<double>();
			var pan = new PanGestureRecognizer();
			pan.PanUpdated += (_, e) =>
			{
				if (e.StatusType != GestureStatus.Running)
					return;
				totals.Add(e.TotalX);
				border.RenderTransform = new System.Windows.Media.TranslateTransform(e.TotalX, 0);
				border.UpdateLayout();
			};
			view.GestureRecognizers.Add(pan);
			using var manager = new WPFGesturePlatformManager(border, view);

			WithWindowPointer(border, (_, move) =>
			{
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
				foreach (var x in new[] { 40.0, 60.0, 80.0 })
				{
					move(x, 20);
					border.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
				}
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
			});

			// An app that sets TranslationX = TotalX follows the pointer, as on WinUI. (Capturing the mouse
			// replays the current move, so a total can repeat.)
			Assert.Equal([20.0, 40.0, 60.0], totals.Distinct());
		});
	}

	[Fact]
	public void ViewThatShiftsBetweenPressAndRelease_UnderAStillPointer_IsStillTapped()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var border = new Border { Width = 100, Height = 100 };
			var taps = 0;
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) => taps++;
			view.GestureRecognizers.Add(tap);
			using var manager = new WPFGesturePlatformManager(border, view);

			WithWindowPointer(border, (_, _) =>
			{
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
				// Layout settling (for example a toolbar collapsing) moves the view, not the mouse.
				border.RenderTransform = new System.Windows.Media.TranslateTransform(0, -44);
				border.UpdateLayout();
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
			});

			Assert.Equal(1, taps);
		});
	}

	[Fact]
	public void PressThatMovesBeyondTapToleranceAndReturns_IsNotATap()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = 0;
			var view = new MauiGrid();
			var tap = new TapGestureRecognizer();
			tap.Tapped += (_, _) => taps++;
			view.GestureRecognizers.Add(tap);
			var border = new Border();
			var position = new System.Windows.Point(10, 10);
			var original = WPFGesturePlatformManager.PointerPosition;
			WPFGesturePlatformManager.PointerPosition = (_, _) => position;
			try
			{
				using var manager = new WPFGesturePlatformManager(border, view);
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
				position = new System.Windows.Point(60, 10);
				border.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
				position = new System.Windows.Point(10, 10);
				border.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseMoveEvent });
				border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
				Assert.Equal(0, taps);

				Click(border, MouseButton.Left);
				Assert.Equal(1, taps);
			}
			finally
			{
				WPFGesturePlatformManager.PointerPosition = original;
			}
		});
	}

	[Fact]
	public void RemovingADropRecognizer_RestoresABoundAllowDrop()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var border = new Border();
			System.Windows.Data.BindingOperations.SetBinding(border, UIElement.AllowDropProperty, new System.Windows.Data.Binding { Source = false });

			using (var manager = new WPFGesturePlatformManager(border, view))
			{
				var drop = new DropGestureRecognizer();
				view.GestureRecognizers.Add(drop);
				Assert.True(border.AllowDrop);
				view.GestureRecognizers.Remove(drop);
				Assert.True(System.Windows.Data.BindingOperations.IsDataBound(border, UIElement.AllowDropProperty));
				Assert.False(border.AllowDrop);
				view.GestureRecognizers.Add(drop);
			}

			Assert.True(System.Windows.Data.BindingOperations.IsDataBound(border, UIElement.AllowDropProperty));
		});
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RemovingADropRecognizer_KeepsAnAllowDropValueTheAppSetWhileItWasAttached(bool literal)
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var border = new Border();
			using var manager = new WPFGesturePlatformManager(border, view);
			var drop = new DropGestureRecognizer();
			view.GestureRecognizers.Add(drop);

			var binding = new System.Windows.Data.Binding { Source = true };
			if (literal)
				border.AllowDrop = true;
			else
				System.Windows.Data.BindingOperations.SetBinding(border, UIElement.AllowDropProperty, binding);
			view.GestureRecognizers.Remove(drop);

			if (literal)
				Assert.Equal(true, border.ReadLocalValue(UIElement.AllowDropProperty));
			else
				Assert.Same(binding, System.Windows.Data.BindingOperations.GetBinding(border, UIElement.AllowDropProperty));
		});
	}

	[Fact]
	public void FilesDroppedFromAnotherApp_ReachTheDropRecognizer()
	{
		WpfApplicationHost.Run(_ =>
		{
			var view = new MauiGrid();
			var drop = new DropGestureRecognizer();
			object? files = null;
			drop.Drop += (_, e) => files = e.Data.Properties["FileDrop"];
			view.GestureRecognizers.Add(drop);
			var border = new Border();
			using var manager = new WPFGesturePlatformManager(border, view);

			var data = new DataObject();
			data.SetData(DataFormats.FileDrop, new[] { @"C:\temp\notes.txt" });
			// DragEventArgs has no public constructor; WPF raises it only from a real OLE drag.
			var ctor = typeof(System.Windows.DragEventArgs).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
				.Single(c => c.GetParameters().Length == 5);
			var args = (System.Windows.DragEventArgs)ctor.Invoke([data, DragDropKeyStates.None, DragDropEffects.Copy, border, new System.Windows.Point(1, 1)]);
			args.RoutedEvent = DragDrop.DropEvent;
			border.RaiseEvent(args);

			Assert.True(args.Handled);
			Assert.Equal(new[] { @"C:\temp\notes.txt" }, files);
		});
	}

	[Fact]
	public void TwoQuickTapsAfterARejectedPress_AreADoubleTapEvenWhenWpfRestartsItsClickCount()
	{
		WpfApplicationHost.Run(_ =>
		{
			var taps = new List<int>();
			var view = new MauiGrid();
			var single = new TapGestureRecognizer { NumberOfTapsRequired = 1 };
			single.Tapped += (_, _) => taps.Add(1);
			var @double = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
			@double.Tapped += (_, _) => taps.Add(2);
			view.GestureRecognizers.Add(single);
			view.GestureRecognizers.Add(@double);
			var border = new Border();

			using var manager = new WPFGesturePlatformManager(border, view);
			var start = s_clock += 10_000;
			// WPF anchors ClickCount to the press at `start`, which leaves the view and is not a tap,
			// so it reports 1, 2, 1 although the last two taps are only 100 ms apart.
			border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, start, MouseButton.Left) { RoutedEvent = Mouse.MouseDownEvent });
			border.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, start) { RoutedEvent = Mouse.MouseLeaveEvent });
			border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, start, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent });
			Click(border, MouseButton.Left, clickCount: 2, timestamp: start + 450);
			Click(border, MouseButton.Left, clickCount: 1, timestamp: start + 550);

			Assert.Equal([1, 2], taps);
		});
	}

	static int s_clock = 1_000_000;

	// clickCount 1 starts a new series well outside the double-click time; a higher count follows
	// the previous click closely, as WPF reports it for real input.
	static void Click(UIElement element, MouseButton button, int clickCount = 1, int? timestamp = null)
	{
		var time = timestamp ?? (s_clock += clickCount >= 2 ? 10 : 10_000);
		s_clock = Math.Max(s_clock, time);
		var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = Mouse.MouseDownEvent };
		// WPF computes ClickCount from real input only; synthetic events need it set explicitly.
		typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(down, clickCount);
		element.RaiseEvent(down);
		element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, time, button) { RoutedEvent = Mouse.MouseUpEvent });
	}
}
