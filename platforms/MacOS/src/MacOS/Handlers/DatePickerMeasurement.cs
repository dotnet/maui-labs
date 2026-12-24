using AppKit;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Platforms.MacOS.Handlers;

static class DatePickerMeasurement
{
    /// <summary>
    /// NSDatePicker.IntrinsicContentSize isn't updated when the shown elements or the value change, so a picker measured
    /// by it can cut its text off. The cell sizes itself to what it currently shows.
    /// </summary>
    public static Size Measure(NSDatePicker picker, IView view, Size measured, double widthConstraint, double heightConstraint)
    {
        if (picker.Cell is not { } cell)
            return measured;

        var fitting = cell.CellSize;
        var width = IsRequested(view.Width) ? measured.Width : Fit(measured.Width, fitting.Width, widthConstraint, view.MinimumWidth, view.MaximumWidth);
        var height = IsRequested(view.Height) ? measured.Height : Fit(measured.Height, fitting.Height, heightConstraint, view.MinimumHeight, view.MaximumHeight);
        return new Size(width, height);
    }

    /// <summary>The picker's measured size changes with its format and value, so MAUI has to measure it again.</summary>
    public static void Invalidate(NSDatePicker picker, IView view)
    {
        picker.InvalidateIntrinsicContentSize();
        view.InvalidateMeasure();
    }

    static double Fit(double measured, double fitting, double constraint, double minimum, double maximum)
    {
        var size = Math.Max(measured, Math.Ceiling(fitting));
        if (!double.IsNaN(constraint) && !double.IsInfinity(constraint))
            size = Math.Min(size, constraint);
        if (IsRequested(minimum))
            size = Math.Max(size, minimum);
        return IsRequested(maximum) ? Math.Min(size, maximum) : size;
    }

    static bool IsRequested(double value) => value >= 0 && double.IsFinite(value);
}
