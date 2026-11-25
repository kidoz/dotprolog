namespace DotProlog.Runtime;

/// <summary>
/// Holds a host call for as long as an enumeration lives.
/// </summary>
/// <remarks>
/// <para>
/// An enumeration that is abandoned without being disposed must not keep the engine unusable for
/// good. The lease is therefore also given up once the enumerator has been collected. That happens
/// on the finalizer thread, where only the ownership flag and the cancellation token may be written;
/// the next call resets the rest of the machine, as every call does when it starts.
/// </para>
/// <para>
/// The lease is held by the enumerator itself, so it is collected exactly when that is.
/// </para>
/// </remarks>
internal sealed class HostCallLease : IDisposable
{
    private Machine? _machine;
    private readonly CancellationToken _previousToken;
    private readonly bool _restoreToken;

    private HostCallLease(Machine machine, bool restoreToken, CancellationToken previousToken)
    {
        _machine = machine;
        _restoreToken = restoreToken;
        _previousToken = previousToken;
    }

    /// <summary>Takes ownership of <paramref name="machine"/> for an enumeration.</summary>
    internal static HostCallLease Acquire(Machine machine)
    {
        machine.AcquireHostCall();
        return new HostCallLease(machine, restoreToken: false, previousToken: CancellationToken.None);
    }

    /// <summary>
    /// Takes ownership of <paramref name="machine"/> for an enumeration and installs
    /// <paramref name="cancellationToken"/> on it for the duration of the call.
    /// </summary>
    internal static HostCallLease AcquireWithCancellation(Machine machine, CancellationToken cancellationToken)
    {
        machine.AcquireHostCall();
        var lease = new HostCallLease(machine, restoreToken: true, previousToken: machine.CancellationToken);
        machine.CancellationToken = cancellationToken;

        return lease;
    }

    /// <summary>Ends the call on the thread that owns the machine.</summary>
    public void Dispose()
    {
        var machine = Interlocked.Exchange(ref _machine, null);
        if (machine is null)
        {
            return;
        }

        RestoreToken(machine);
        machine.ReleaseHostCall();
        GC.SuppressFinalize(this);
    }

    // The enumerator was dropped without being disposed.
    ~HostCallLease() => Abandon();

    /// <summary>
    /// Gives the call up without touching the machine's state, for an enumerator that was dropped
    /// without being disposed and is now collected. Only the cancellation token and the ownership
    /// flag are written; the next call resets the rest, as every call does when it starts.
    /// </summary>
    internal void Abandon()
    {
        var machine = Interlocked.Exchange(ref _machine, null);
        if (machine is null)
        {
            return;
        }

        RestoreToken(machine);
        machine.AbandonHostCall();
    }

    // The token goes back while the call is still owned. Given up first, the machine could be taken
    // and a token of its new call installed before this wrote the old one over it.
    private void RestoreToken(Machine machine)
    {
        if (_restoreToken)
        {
            machine.CancellationToken = _previousToken;
        }
    }
}
