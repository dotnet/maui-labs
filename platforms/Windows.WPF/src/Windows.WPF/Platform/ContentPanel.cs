#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using Size = System.Windows.Size;

namespace Microsoft.Maui.Platforms.Windows.WPF
{
	public class ContentPanel : Panel
	{
		FrameworkElement? _content;

		internal FrameworkElement? Content
		{
			get => _content;
			set
			{
				_content = value;
				AddContent(_content);
			}
		}

		internal Func<double, double, Microsoft.Maui.Graphics.Size>? CrossPlatformMeasure { get; set; }
		internal Func<Graphics.Rect, Microsoft.Maui.Graphics.Size>? CrossPlatformArrange { get; set; }

		protected override global::System.Windows.Size MeasureOverride(global::System.Windows.Size availableSize)
		{
			if (CrossPlatformMeasure == null || (availableSize.Width * availableSize.Height == 0))
			{
				return base.MeasureOverride(availableSize);
			}

			var measure = CrossPlatformMeasure(availableSize.Width, availableSize.Height);

			// CrossPlatformMeasure has already measured the content through its handler at the
			// constraint MAUI chose. Measuring it again with this panel's (narrower) desired size
			// would re-run MAUI's measure and overwrite the DesiredSize that MAUI's arrange uses,
			// so only measure children whose measure is still invalid (e.g. ones MAUI skipped).
			// On unbounded axes (ScrollView) use MAUI's size so they don't cache an unconstrained size.
			var fallbackSize = new Size(
				double.IsInfinity(availableSize.Width) ? measure.Width : availableSize.Width,
				double.IsInfinity(availableSize.Height) ? measure.Height : availableSize.Height);

			foreach (System.Windows.UIElement child in Children)
			{
				if (!child.IsMeasureValid)
					child.Measure(fallbackSize);
			}

			return new Size(measure.Width, measure.Height);
		}

		protected override global::System.Windows.Size ArrangeOverride(global::System.Windows.Size finalSize)
		{
			if (CrossPlatformArrange == null)
			{
				return base.ArrangeOverride(finalSize);
			}

			var width = finalSize.Width;
			var height = finalSize.Height;

			var actual = CrossPlatformArrange(new Graphics.Rect(0, 0, width, height));

			return new global::System.Windows.Size(Math.Max(0, actual.Width), Math.Max(0, actual.Height));
		}

		public ContentPanel()
		{
		}

		void AddContent(FrameworkElement? content)
		{
			if (content == null)
				return;

			if (!Children.Contains(_content))
				Children.Add(_content);
		}
	}
}