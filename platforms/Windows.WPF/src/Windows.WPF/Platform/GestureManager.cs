#if NET10_0
#nullable enable
using System.Windows;
using Microsoft.Maui.Controls;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	/// <summary>
	/// Attaches MAUI gesture recognizers to WPF FrameworkElements on MAUI 10, which has no
	/// platform gesture-manager factory. The work is delegated to the same
	/// <see cref="WPFGesturePlatformManager"/> that MAUI 11 creates through its factory.
	/// </summary>
	public static class GestureManager
	{
		static readonly DependencyProperty GestureManagerProperty =
			DependencyProperty.RegisterAttached(
				"GestureManager",
				typeof(object),
				typeof(GestureManager),
				new PropertyMetadata(null));

		public static void SetupGestures(FrameworkElement platformView, IView virtualView)
		{
			Teardown(platformView);

			if (virtualView is not View mauiView || mauiView.GestureRecognizers.Count == 0)
				return;

			var manager = new WPFGesturePlatformManager(platformView, mauiView);

			// Release the recognizers and mouse hooks when the handler disconnects, not only when the
			// same element is mapped again; a detached element may otherwise keep the view alive.
			void OnHandlerChanging(object? sender, HandlerChangingEventArgs e) => Teardown(platformView);
			mauiView.HandlerChanging += OnHandlerChanging;
			platformView.SetValue(GestureManagerProperty, new Attachment(manager, () => mauiView.HandlerChanging -= OnHandlerChanging));
		}

		static void Teardown(FrameworkElement platformView)
		{
			if (platformView.GetValue(GestureManagerProperty) is Attachment attachment)
			{
				platformView.ClearValue(GestureManagerProperty);
				attachment.Unsubscribe();
				attachment.Manager.Dispose();
			}
		}

		sealed record Attachment(WPFGesturePlatformManager Manager, Action Unsubscribe);
	}
}
#endif