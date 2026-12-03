using System.Runtime.ExceptionServices;

namespace LongevityWorldCup.Website.Tools;

internal sealed class CoalescingAction(Action action)
{
    private readonly Lock _gate = new();
    private bool _running;
    private bool _pending;

    public void Invoke()
    {
        lock (_gate)
        {
            if (_running)
            {
                _pending = true;
                return;
            }
            _running = true;
        }

        ExceptionDispatchInfo? failure = null;
        while (true)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // A concurrent caller already returned. Finish its requested pass before reporting the failure.
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }

            lock (_gate)
            {
                if (!_pending)
                {
                    _running = false;
                    break;
                }
                _pending = false;
            }
        }
        failure?.Throw();
    }
}
