using System.Windows;
using System.Windows.Controls;
using WSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WColor = System.Windows.Media.Color;

namespace HandlerTests;

public class PickerHandlerTests
{
	[Fact]
	public void MapTitle_SetsTextWhenNoSelection()
	{
		StaHelper.RunOnSta(() =>
		{
			var comboBox = new ComboBox { MinWidth = 100 };
			// Simulate no selection
			comboBox.SelectedIndex = -1;
			// Title should be settable as text
			comboBox.Text = "Select an item";
			Assert.Equal("Select an item", comboBox.Text);
		});
	}

	[Fact]
	public void MapTitleColor_SetsForeground()
	{
		StaHelper.RunOnSta(() =>
		{
			var comboBox = new ComboBox();
			var color = Microsoft.Maui.Graphics.Colors.Green;
			var brush = new WSolidColorBrush(WColor.FromArgb(
				(byte)(color.Alpha * 255), (byte)(color.Red * 255),
				(byte)(color.Green * 255), (byte)(color.Blue * 255)));
			comboBox.Foreground = brush;

			var actual = (WSolidColorBrush)comboBox.Foreground;
			Assert.Equal(0, actual.Color.R);
			Assert.True(actual.Color.G > 100); // Green
			Assert.Equal(0, actual.Color.B);
		});
	}

	[Fact]
	public void MapItems_PopulatesComboBox()
	{
		StaHelper.RunOnSta(() =>
		{
			var comboBox = new ComboBox();
			var items = new[] { "Apple", "Banana", "Cherry" };
			foreach (var item in items)
				comboBox.Items.Add(item);

			Assert.Equal(3, comboBox.Items.Count);
			Assert.Equal("Apple", comboBox.Items[0]);
			Assert.Equal("Banana", comboBox.Items[1]);
			Assert.Equal("Cherry", comboBox.Items[2]);
		});
	}

	[Fact]
	public void PickerTemplate_ContainsAFocusableEditorOnlyWhileEditable()
	{
		StaHelper.RunOnSta(() =>
		{
			// An editable ComboBox is not a Tab stop itself; it forwards focus and typing to
			// PART_EditableTextBox. Without that part an editable picker can't be edited and a modal
			// containing one falls back to focusing its own overlay. A non-editable picker must not
			// contain the part, because ComboBoxAutomationPeer exposes it as an Edit child.
			var appBorder = new WSolidColorBrush(WColor.FromRgb(1, 2, 3));
			var appStyle = new System.Windows.Style(typeof(ComboBox));
			appStyle.Setters.Add(new System.Windows.Setter(Control.BorderBrushProperty, appBorder));
			appStyle.Setters.Add(new System.Windows.Setter(Control.BorderThicknessProperty, new System.Windows.Thickness(0)));
			var comboBox = Microsoft.Maui.Handlers.WPF.PickerHandler.CreateComboBox();
			comboBox.Text = "Typed";
			System.Windows.Automation.AutomationProperties.SetName(comboBox, "Fruit");
			var host = new StackPanel { Width = 300 };
			host.Resources[typeof(ComboBox)] = appStyle;
			host.Children.Add(comboBox);
			void Layout()
			{
				comboBox.ApplyTemplate();
				comboBox.InvalidateMeasure();
				host.InvalidateMeasure();
				host.Measure(new System.Windows.Size(300, double.PositiveInfinity));
				host.Arrange(new System.Windows.Rect(host.DesiredSize));
			}
			bool HasEditPeer() => new System.Windows.Automation.Peers.ComboBoxAutomationPeer(comboBox).GetChildren()?
				.Any(peer => peer.GetAutomationControlType() == System.Windows.Automation.Peers.AutomationControlType.Edit) == true;

			Layout();
			var readOnlyHeight = comboBox.ActualHeight;
			Assert.Equal(32, readOnlyHeight, 1);
			Assert.Null(comboBox.Template.FindName("PART_EditableTextBox", comboBox));
			Assert.False(HasEditPeer());
			Assert.Same(appBorder, comboBox.BorderBrush);

			comboBox.IsEditable = true;
			Layout();
			var editor = Assert.IsType<TextBox>(comboBox.Template.FindName("PART_EditableTextBox", comboBox));
			Assert.False(System.Windows.Input.KeyboardNavigation.GetIsTabStop(comboBox));
			Assert.True(editor.Focusable && System.Windows.Input.KeyboardNavigation.GetIsTabStop(editor) && !editor.IsReadOnly);
			Assert.Equal("Typed", editor.Text);
			Assert.Equal("Fruit", System.Windows.Automation.AutomationProperties.GetName(editor));
			Assert.True(HasEditPeer());
			Assert.Same(appBorder, comboBox.BorderBrush);
			// Editing doesn't change the picker's size.
			Assert.Equal(readOnlyHeight, comboBox.ActualHeight, 1);
			// The editor has no focus visual of its own, so the field draws a focus outline with its own
			// stroke; the app style removes the border, which must not hide it.
			var focusOutline = Assert.IsType<System.Windows.Controls.Border>(comboBox.Template.FindName("FocusOutline", comboBox));
			Assert.False(focusOutline.IsHitTestVisible);
			Assert.True(focusOutline.BorderThickness.Left > 0);

			// The editor fills the field's height, so clicks above or below the text edit rather than
			// open the list, and it stops short of the chevron so the chevron still opens the list.
			var box = (FrameworkElement)comboBox.Template.FindName("Box", comboBox);
			var chevron = (FrameworkElement)comboBox.Template.FindName("Chevron", comboBox);
			var editorBounds = editor.TransformToAncestor(box).TransformBounds(new System.Windows.Rect(editor.RenderSize));
			var chevronBounds = chevron.TransformToAncestor(box).TransformBounds(new System.Windows.Rect(chevron.RenderSize));
			Assert.Equal(box.ActualHeight, editorBounds.Height, 1);
			Assert.True(editorBounds.Right <= chevronBounds.Left, $"editor {editorBounds} overlaps chevron {chevronBounds}");

			comboBox.IsEditable = false;
			Layout();
			Assert.Null(comboBox.Template.FindName("PART_EditableTextBox", comboBox));
			Assert.False(HasEditPeer());
		});
	}
	[Fact]
	public void MapSelectedIndex_SetsSelection()
	{
		StaHelper.RunOnSta(() =>
		{
			var comboBox = new ComboBox();
			comboBox.Items.Add("A");
			comboBox.Items.Add("B");
			comboBox.Items.Add("C");

			comboBox.SelectedIndex = 1;
			Assert.Equal(1, comboBox.SelectedIndex);
			Assert.Equal("B", comboBox.SelectedItem);
		});
	}
}
