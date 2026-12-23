// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace PinataLabs.ImagePastel.Tests.TestUtilities;

/// <summary>
/// A time provider whose one running timer fires only when <see cref="Expire"/> is called, however long
/// the test takes.
/// </summary>
internal sealed class ManualDeadline : TimeProvider
{
    private volatile ManualTimer running;

    /// <summary>Fires the running timer, and throws if there is none, as nothing would end the wait for it.</summary>
    public void Expire()
        => (this.running ?? throw new InvalidOperationException("No deadline is running.")).Fire();

    public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        => this.running = new ManualTimer(this, callback, state);

    private sealed class ManualTimer(ManualDeadline owner, TimerCallback callback, object state) : ITimer
    {
        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => owner.running = null;

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
