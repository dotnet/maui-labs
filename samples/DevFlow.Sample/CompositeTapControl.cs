#if IOS || MACCATALYST
using CoreGraphics;
using Microsoft.Maui.Handlers;
using UIKit;

namespace DevFlow.Sample;

/// <summary>
/// A control built like UIKit's UIColorWell: the platform control registers nothing for a tap on
/// itself, and the tap lands on private UIButtons inside it, one per segment, whose primary
/// actions do the work. None of those buttons has an element id.
/// </summary>
public class CompositeTapControl : View
{
    public IReadOnlyList<string> Segments { get; init; } = ["Well"];

    public event EventHandler<string>? Activated;

    internal void RaiseActivated(string segment) => Activated?.Invoke(this, segment);
}

public class CompositeTapControlHandler : ViewHandler<CompositeTapControl, CompositeTapControlHandler.PlatformControl>
{
    public CompositeTapControlHandler() : base(ViewMapper)
    {
    }

    protected override PlatformControl CreatePlatformView() => new(VirtualView.Segments);

    protected override void ConnectHandler(PlatformControl platformView)
    {
        base.ConnectHandler(platformView);
        platformView.ValueChanged += OnValueChanged;
    }

    protected override void DisconnectHandler(PlatformControl platformView)
    {
        platformView.ValueChanged -= OnValueChanged;
        base.DisconnectHandler(platformView);
    }

    void OnValueChanged(object? sender, EventArgs e)
    {
        if (PlatformView.LastSegment is { } segment)
            VirtualView?.RaiseActivated(segment);
    }

    public sealed class PlatformControl : UIControl
    {
        readonly UIButton[] _buttons;

        public PlatformControl(IReadOnlyList<string> segments)
        {
            _buttons = segments.Select(segment =>
            {
                var button = new UIButton(UIButtonType.System);
                button.SetTitle(segment, UIControlState.Normal);
                button.AddAction(
                    UIAction.Create(_ =>
                    {
                        LastSegment = segment;
                        SendActionForControlEvents(UIControlEvent.ValueChanged);
                    }),
                    UIControlEvent.PrimaryActionTriggered);
                AddSubview(button);
                return button;
            }).ToArray();
        }

        public string? LastSegment { get; private set; }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            var width = Bounds.Width / Math.Max(1, _buttons.Length);
            for (var i = 0; i < _buttons.Length; i++)
                _buttons[i].Frame = new CGRect(i * width, 0, width, Bounds.Height);
        }

        public override CGSize SizeThatFits(CGSize size) => new(size.Width, 44);
    }
}
#endif
