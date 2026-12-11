using System.Runtime.CompilerServices;
using AppKit;
using CoreGraphics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace MacOS.RuntimeTests.Scenarios.BorderLabelMeasure;

static class Registration
{
    [ModuleInitializer]
    public static void Register() =>
        ScenarioRegistry.Register(new("border-label-measure", 5, context => new BorderLabelMeasureScenario().CreateDelegate(context),
            ExpectedAssertions: 38));
}

/// <summary>
/// Pill badges - a padded Border around an <c>Auto,*</c> Grid with an icon Label and a single-line, tail-truncated
/// FormattedText Label - placed with HorizontalOptions=Start in a <c>*,Auto</c> Grid and a stack, inside a card that a
/// responsive hero moves when the window narrows (its SizeChanged handler swaps the hero's columns for rows and
/// shrinks its padding while it's being arranged). The interim pass measures the card's rows narrower than they end
/// up; the next pass measures them again at their final width but keeps their frames, so they must still arrange
/// their badges from the new measure. Unfixed, the rows kept the interim arrangement: a 10-point sliver narrower than
/// the badge's own padding, and a badge cut to its first letter.
/// </summary>
sealed class BorderLabelMeasureScenario : MauiRuntimeScenario
{
    const double WideWidth = 1000;
    const double NarrowWidth = 540;
    const double SideBySideWidth = 600;
    // Padding 10 on each side plus the default 1-point stroke on each side.
    const double PillChrome = 22;
    const double ColumnSpacing = 6;
    const double RowSpacing = 12;
    const double TruncationSlack = 10;

    static readonly string[] TypeNames = ["NSSwitch", "NSSlider", "NSButton"];

    sealed record Badge(ContentView View, Border Pill, Grid Content, Label Icon, Label Text, Span TypeName, Span Framework);

    const int TableArranges = 10;

    /// <summary>Counts the measures its parent makes.</summary>
    sealed class MeasureCounter : ContentView
    {
        public int Count { get; private set; }

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            Count++;
            return base.MeasureOverride(widthConstraint, heightConstraint);
        }
    }

    readonly MeasureCounter _tableRowCounter = new() { Content = new Label { Text = "Uneven table row" } };
    TableView _table = null!;
    readonly List<Badge> _badges = [];
    readonly List<Badge> _freshBadges = [];
    readonly List<VerticalStackLayout> _freshHosts = [];
    readonly List<Label> _referenceTexts = [];
    Label _referenceIcon = null!;
    Border _hero = null!;
    Grid _heroGrid = null!;
    View _showcase = null!;
    bool? _sideBySide;

    public override async Task RunAsync(RuntimeTestContext evidence, Window window)
    {
        await SettleAsync();
        // Like a badge naming its target's platform view, the text and visibility arrive after the first layout.
        for (var i = 0; i < _badges.Count; i++)
        {
            _badges[i].TypeName.Text = TypeNames[i];
            _badges[i].Framework.Text = "AppKit";
            _badges[i].Pill.IsVisible = true;
        }
        await SettleAsync();
        var native = (NSWindow)window.Handler!.PlatformView!;
        await VerifyAsync(evidence, native, "wide");

        await ResizeAsync(native, NarrowWidth);
        if (_badges[0].Pill.Width < PillChrome)
        {
            Record(evidence, native, "narrow");
            evidence.Assert(true, $"Unfixed AppKit keeps the interim arrangement: the first badge is {_badges[0].Pill.Width} wide, narrower than its {PillChrome}-point padding and stroke.");
            evidence.BaselineFailure("border-label-measure.stale-arrangement",
                "BASELINE_BADGE: a re-measured row kept its frame and the badge arrangement of an earlier, narrower measure.");
            return;
        }
        await VerifyAsync(evidence, native, "narrow");

        await ResizeAsync(native, WideWidth);
        await VerifyAsync(evidence, native, "wide-again");
        await ResizeAsync(native, NarrowWidth);
        await VerifyAsync(evidence, native, "narrow-again");

        await VerifyUnchangedTableRowAsync(evidence);
    }

    // A TableView measures its uneven rows against an unbounded height on every arrange, and each row then measures
    // itself against its bounds in Layout(): that row needs no second measure when its frame stays the same.
    async Task VerifyUnchangedTableRowAsync(RuntimeTestContext evidence)
    {
        var handler = (IViewHandler)_table.Handler!;
        var row = (NSView)((IView)_tableRowCounter.Parent).Handler!.PlatformView!;
        var frame = row.Frame;
        var before = _tableRowCounter.Count;
        for (var i = 0; i < TableArranges; i++)
        {
            handler.PlatformArrange(_table.Frame);
            // Run the layout pass each arrange would get, rather than one coalesced pass.
            row.Window?.LayoutIfNeeded();
            await RuntimeTestContext.FlushMainQueueAsync();
        }
        var measures = _tableRowCounter.Count - before;
        evidence.WriteJson("table-row.json", new { arranges = TableArranges, measures, before = frame.ToString(), after = row.Frame.ToString() });
        evidence.Assert(row.Frame == frame && frame.Height > 0,
            $"Arranging the TableView again keeps its row's frame; before {frame}, after {row.Frame}.",
            "border-label-measure.table-row-frame");
        evidence.Assert(measures == TableArranges,
            $"Each TableView arrange measures an unchanged uneven row once; {measures} measures for {TableArranges} arranges.",
            "border-label-measure.table-row-measures");
        evidence.Pass("unchanged-table-row");
    }

    static async Task ResizeAsync(NSWindow window, double width)
    {
        window.SetFrame(new CGRect(window.Frame.X, window.Frame.Y, width, window.Frame.Height), true);
        await SettleAsync();
    }

    static async Task SettleAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            await RuntimeTestContext.FlushMainQueueAsync();
            await Task.Delay(100);
        }
    }

    // The space each row offers its badge: a star column beside the trailing control's Auto column, or the stack's width.
    double[] ExpectedWidths() => _badges.Select(badge => badge.View.Parent is Grid row
        ? row.Width - RowSpacing - row.Children.OfType<View>().Single(child => child != badge.View).DesiredSize.Width
        : ((View)badge.View.Parent).Width).ToArray();

    double[] NaturalWidths() =>
        _referenceTexts.Select(text => PillChrome + _referenceIcon.Width + ColumnSpacing + text.Width).ToArray();

    object Record(RuntimeTestContext evidence, NSWindow window, string phase)
    {
        var snapshot = new
        {
            phase,
            sideBySide = _sideBySide,
            hero = new { _hero.Width, padding = _hero.Padding.Left },
            reference = new { icon = _referenceIcon.Width, texts = _referenceTexts.Select(t => t.Width).ToArray() },
            offered = ExpectedWidths(),
            natural = NaturalWidths(),
            badges = _badges.Select(b => new
            {
                row = ((View)b.View.Parent).Width,
                border = new { b.Pill.Width, b.Pill.Height },
                grid = new { b.Content.X, b.Content.Width },
                icon = new { b.Icon.X, b.Icon.Width },
                text = new { b.Text.X, b.Text.Width },
            }).ToArray(),
        };
        evidence.AppendJson("badges.jsonl", snapshot);
        // Captured after reading the geometry: drawing lays out whatever still needs it.
        evidence.Capture(window.ContentView!, $"{phase}.png");
        return snapshot;
    }

    async Task VerifyAsync(RuntimeTestContext evidence, NSWindow window, string phase)
    {
        Record(evidence, window, phase);
        var expected = ExpectedWidths();
        var natural = NaturalWidths();
        var actual = _badges.Select(b => (b.Pill.Width, Content: b.Content.Width, b.Text.X, Text: b.Text.Width)).ToArray();

        // The same badges laid out from scratch at the width each row offers.
        for (var i = 0; i < _freshHosts.Count; i++)
            _freshHosts[i].WidthRequest = expected[i];
        await SettleAsync();
        evidence.AppendJson("badges.jsonl", new { phase, fresh = _freshBadges.Select(b => b.Pill.Width).ToArray() });

        for (var i = 0; i < _badges.Count; i++)
        {
            var (width, content, textX, text) = actual[i];
            var fresh = _freshBadges[i].Pill.Width;
            evidence.Assert(fresh > PillChrome && Math.Abs(width - fresh) < 0.5,
                $"{phase}: the {TypeNames[i]} badge is as wide as the same badge laid out from scratch in the {expected[i]} points its row offers; expected {fresh}, actual {width}.",
                $"border-label-measure.{phase}.fresh-width");
            // MAUI's layout: the offered width capped at the natural width. A truncated AppKit text cell measures its
            // ellipsized text, up to about a glyph under the offer.
            var withinLayout = natural[i] <= expected[i]
                ? Math.Abs(width - natural[i]) < 0.5
                : width <= expected[i] + 0.5 && width >= expected[i] - TruncationSlack;
            evidence.Assert(withinLayout,
                $"{phase}: the {TypeNames[i]} badge takes the offered {expected[i]} points up to its natural {natural[i]}; actual {width}.",
                $"border-label-measure.{phase}.border-width");
            evidence.Assert(Math.Abs(content - (width - PillChrome)) < 0.5 && text > 0 && textX + text <= content + 0.5,
                $"{phase}: the {TypeNames[i]} badge's content fills it inside its padding and stroke with its text inside; badge {width}, content {content}, text {textX} + {text}.",
                $"border-label-measure.{phase}.content");
        }
        evidence.Pass(phase);
    }

    void UpdateHeroLayout()
    {
        var sideBySide = _hero.Width >= SideBySideWidth;
        if (_sideBySide == sideBySide)
            return;
        _sideBySide = sideBySide;
        _heroGrid.ColumnDefinitions.Clear();
        _heroGrid.RowDefinitions.Clear();
        if (sideBySide)
        {
            _heroGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(3, GridUnitType.Star)));
            _heroGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(2, GridUnitType.Star)));
            Grid.SetColumn(_showcase, 1);
            Grid.SetRow(_showcase, 0);
            _hero.Padding = new Thickness(48, 44);
        }
        else
        {
            _heroGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _heroGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetColumn(_showcase, 0);
            Grid.SetRow(_showcase, 1);
            _hero.Padding = new Thickness(24, 24);
        }
    }

    static Label Icon() => new() { Text = "\u25C6", FontSize = 16, TextColor = Colors.SteelBlue };

    static Label Text(Span typeName, Span framework) => new()
    {
        VerticalTextAlignment = TextAlignment.Center,
        LineBreakMode = LineBreakMode.TailTruncation,
        MaxLines = 1,
        FormattedText = new FormattedString { Spans = { typeName, new Span { Text = "  ", FontSize = 11 }, framework } },
    };

    static Span TypeNameSpan(string? text = null) => new() { Text = text, FontFamily = "Menlo", FontSize = 12, TextColor = Colors.Black };

    static Span FrameworkSpan(string? text = null) => new() { Text = text, FontSize = 11, TextColor = Colors.Gray };

    View CreateBadge(List<Badge> badges, string? typeNameText = null, string? frameworkText = null)
    {
        var icon = Icon();
        var typeName = TypeNameSpan(typeNameText);
        var framework = FrameworkSpan(frameworkText);
        var text = Text(typeName, framework);
        var content = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = ColumnSpacing,
        };
        content.Add(icon, 0, 0);
        content.Add(text, 1, 0);
        var pill = new Border
        {
            Padding = new Thickness(10, 0),
            MinimumHeightRequest = 32,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Stroke = Colors.DarkGray,
            BackgroundColor = Colors.White,
            IsVisible = typeNameText is not null,
            Content = content,
        };
        var view = new ContentView { Content = pill, HorizontalOptions = LayoutOptions.Start };
        badges.Add(new Badge(view, pill, content, icon, text, typeName, framework));
        return view;
    }

    Grid BesideRow(View trailing)
    {
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = RowSpacing,
        };
        var badge = CreateBadge(_badges);
        badge.VerticalOptions = LayoutOptions.Center;
        row.Add(badge, 0, 0);
        row.Add(trailing, 1, 0);
        return row;
    }

    public override Window CreateWindow(IActivationState? activationState)
    {
        var switchRow = BesideRow(new Switch { IsToggled = true });
        var sliderRow = new VerticalStackLayout { Spacing = 8 };
        sliderRow.Add(CreateBadge(_badges));
        sliderRow.Add(new Slider { Value = 0.6 });
        var buttonRow = BesideRow(new Button { Text = "Button" });

        var card = new VerticalStackLayout
        {
            Padding = new Thickness(24, 20),
            Spacing = 18,
            BackgroundColor = Colors.WhiteSmoke,
            Children = { new Label { Text = "These are real native controls" }, switchRow, sliderRow, buttonRow },
        };
        _showcase = new Border { StrokeThickness = 0, Padding = 0, VerticalOptions = LayoutOptions.Center, Content = card };
        var heroText = new VerticalStackLayout
        {
            Spacing = 16,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "One codebase. Truly native.", FontSize = 40 },
                new Label { Text = "Explore every control, API and pattern. Each sample renders with the platform's own controls." },
            },
        };
        _heroGrid = new Grid { ColumnSpacing = 40, RowSpacing = 28, Children = { heroText, _showcase } };
        _hero = new Border { StrokeThickness = 0, Padding = new Thickness(48, 44), BackgroundColor = Colors.MediumPurple, Content = _heroGrid };
        _hero.SizeChanged += (_, _) => UpdateHeroLayout();

        // The same text at its natural width, for the expected badge widths.
        _referenceIcon = Icon();
        _referenceIcon.HorizontalOptions = LayoutOptions.Start;
        var references = new VerticalStackLayout { Spacing = 8, Children = { _referenceIcon } };
        foreach (var name in TypeNames)
        {
            var reference = Text(TypeNameSpan(name), FrameworkSpan("AppKit"));
            reference.HorizontalOptions = LayoutOptions.Start;
            _referenceTexts.Add(reference);
            references.Add(reference);
        }
        foreach (var name in TypeNames)
        {
            var host = new VerticalStackLayout { HorizontalOptions = LayoutOptions.Start, Children = { CreateBadge(_freshBadges, name, "AppKit") } };
            _freshHosts.Add(host);
            references.Add(host);
        }

        _table = new TableView
        {
            HasUnevenRows = true,
            HeightRequest = 120,
            Root = new TableRoot
            {
                new TableSection("Rows")
                {
                    new ViewCell { View = new VerticalStackLayout { Padding = 8, Children = { _tableRowCounter } } },
                },
            },
        };
        references.Add(_table);

        var page = new Grid
        {
            Padding = 20,
            ColumnDefinitions = { new ColumnDefinition(280), new ColumnDefinition(GridLength.Star) },
        };
        page.Add(references, 0, 0);
        page.Add(new ScrollView { Content = new VerticalStackLayout { Children = { _hero } } }, 1, 0);

        return new(new ContentPage { Content = page })
        {
            Title = "AppKit Border and Label measure",
            Width = WideWidth,
            Height = 700,
        };
    }
}
