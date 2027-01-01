using Microsoft.Maui.Dispatching;

namespace Microsoft.Maui.Platforms.Windows.UWP.Handlers;

internal sealed class CollectionUpdateQueue
{
    readonly object _gate = new();
    readonly Queue<Action> _updates = new();
    bool _scheduled;

    public void Enqueue(IDispatcher dispatcher, Action update)
    {
        lock (_gate)
        {
            _updates.Enqueue(update);
            if (_scheduled)
                return;
            _scheduled = true;
        }

        if (!dispatcher.IsDispatchRequired)
        {
            Drain();
            return;
        }
        if (dispatcher.Dispatch(Drain))
            return;
        Clear();
        throw new InvalidOperationException("Could not dispatch CollectionView source update to the UI thread.");
    }

    void Drain()
    {
        while (true)
        {
            Action update;
            lock (_gate)
            {
                if (_updates.Count == 0)
                {
                    _scheduled = false;
                    return;
                }
                update = _updates.Dequeue();
            }
            try
            {
                update();
            }
            catch
            {
                Clear();
                throw;
            }
        }
    }

    void Clear()
    {
        lock (_gate)
        {
            _updates.Clear();
            _scheduled = false;
        }
    }
}
