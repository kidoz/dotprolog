namespace DotProlog.Runtime.Tests;

/// <summary>
/// What a host call leaves behind when it ends: the machine is free again and its cancellation
/// token is the one it had before. That holds for a call whose enumeration is dropped undisposed
/// and collected as well.
/// </summary>
public sealed class HostCallOwnershipTests
{
    // The token goes back while the call is still owned. Given up first, another call could take
    // the machine and install a token of its own, which the old one would then overwrite.
    [Fact]
    public void AnAbandonedCallPutsTheTokenBackAndGivesTheMachineUp()
    {
        using var machine = new Machine(new BytecodeProgram());
        var token = TestContext.Current.CancellationToken;
        var before = machine.CancellationToken;
        var lease = HostCallLease.AcquireWithCancellation(machine, token);
        Assert.Equal(token, machine.CancellationToken);

        lease.Abandon();

        Assert.Equal(before, machine.CancellationToken);
    }

    [Fact]
    public void AnAbandonedCallThatInstalledNoTokenChangesNoToken()
    {
        using var machine = new Machine(new BytecodeProgram());
        var before = machine.CancellationToken;
        var lease = HostCallLease.Acquire(machine);

        lease.Abandon();

        Assert.Equal(before, machine.CancellationToken);
    }

    [Fact]
    public void TheMachineIsFreeAfterACallIsAbandoned()
    {
        using var machine = new Machine(new BytecodeProgram());
        HostCallLease.Acquire(machine).Abandon();

        machine.AcquireHostCall();
        machine.ReleaseHostCall();
    }

    [Fact]
    public void TheMachineIsStillOwnedWhileItsCallIsNotEnded()
    {
        using var machine = new Machine(new BytecodeProgram());
        var lease = HostCallLease.Acquire(machine);

        Assert.Throws<InvalidOperationException>(() => machine.AcquireHostCall());
        Assert.Throws<InvalidOperationException>(() => machine.DiscardCall());
        lease.Dispose();
    }

    // The finalizer runs after a dispose or an earlier abandon: neither may act a second time on a
    // machine that another call owns by then.
    [Fact]
    public void AnAbandonedOrDisposedLeaseDoesNothingWhenAbandonedAgain()
    {
        using var machine = new Machine(new BytecodeProgram());
        var token = TestContext.Current.CancellationToken;
        var before = machine.CancellationToken;

        var abandoned = HostCallLease.AcquireWithCancellation(machine, token);
        abandoned.Abandon();
        var disposed = HostCallLease.Acquire(machine);
        disposed.Dispose();

        machine.AcquireHostCall();
        try
        {
            abandoned.Abandon();
            disposed.Dispose();
            Assert.Equal(before, machine.CancellationToken);
            Assert.Throws<InvalidOperationException>(() => machine.AcquireHostCall());
        }
        finally
        {
            machine.ReleaseHostCall();
        }
    }

    [Fact]
    public void ACompletedCallPutsTheTokenBackAndGivesTheMachineUp()
    {
        using var machine = new Machine(new BytecodeProgram());
        var token = TestContext.Current.CancellationToken;
        var before = machine.CancellationToken;

        using (HostCallLease.AcquireWithCancellation(machine, token))
        {
            Assert.Equal(token, machine.CancellationToken);
        }

        Assert.Equal(before, machine.CancellationToken);
        machine.AcquireHostCall();
        machine.ReleaseHostCall();
    }
}
