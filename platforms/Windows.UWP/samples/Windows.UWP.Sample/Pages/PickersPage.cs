using System.Collections.ObjectModel;
using Microsoft.Maui.Controls;

namespace UwpSample.Pages;

public sealed class PickersPage : ContentPage
{
    public PickersPage()
    {
        Title = "Pickers";
        var status = new Label { Text = "Choose a value" };
        var choices = new ObservableCollection<string> { "First", "Second", "Third" };
        var picker = new Picker { Title = "Choose an item", ItemsSource = choices };
        picker.SelectedIndexChanged += (_, _) => status.Text = $"Picker: {picker.SelectedItem ?? "none"}";
        var addChoice = new Button { Text = "Add a picker item" };
        addChoice.Clicked += (_, _) => choices.Add($"Item {choices.Count + 1}");
        var datePicker = new DatePicker
        {
            Date = null, MinimumDate = new DateTime(2020, 1, 15),
            MaximumDate = new DateTime(2030, 11, 20), Format = "dddd, d MMMM yyyy",
        };
        datePicker.DateSelected += (_, e) => status.Text = $"Date: {e.NewDate:d}";
        var timePicker = new TimePicker { Time = null, Format = "HH:mm:ss" };
        timePicker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TimePicker.Time))
                status.Text = $"Time: {timePicker.Time}";
        };
        var reset = new Button { Text = "Clear date and time" };
        reset.Clicked += (_, _) => { datePicker.Date = null; timePicker.Time = null; };

        Content = SamplePageLayout.Scroll(
            status, picker, addChoice, new Label { Text = "Date (empty until confirmed)" },
            datePicker, new Label { Text = "Time (empty until confirmed)" }, timePicker, reset);
    }
}
