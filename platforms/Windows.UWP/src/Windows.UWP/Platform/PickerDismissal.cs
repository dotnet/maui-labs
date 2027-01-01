namespace Microsoft.Maui.Platforms.Windows.UWP;

internal static class PickerDismissal
{
    static object? _owner;
    static Action? _dismiss;

    public static void Register(object owner, Action dismiss)
    {
        _owner = owner;
        _dismiss = dismiss;
    }

    public static void Unregister(object owner)
    {
        if (ReferenceEquals(_owner, owner))
        {
            _owner = null;
            _dismiss = null;
        }
    }

    public static bool Dismiss()
    {
        if (_dismiss is not { } dismiss)
            return false;

        dismiss();
        return true;
    }
}
