// Copyright (c) PinataLabs.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PinataLabs.ImagePastel.Tests.TestUtilities;

/// <summary>
/// Fails a test whose task never ends, instead of hanging the test run.
/// </summary>
internal static class HangGuard
{
    // Not a speed limit. A continuation on a busy CI runner has waited over a minute for a pool thread (#465).
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    public static async Task<T> WaitAsync<T>(Task<T> task)
    {
        await WaitAsync((Task)task);
        return await task;
    }

    public static async Task WaitAsync(Task task)
    {
        CancellationToken testToken = TestContext.Current.CancellationToken;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        await Task.WhenAny(task, Task.Delay(Limit, stop.Token));
        testToken.ThrowIfCancellationRequested();
        Assert.True(task.IsCompleted, $"Hang guard: the task has not ended after {Limit}. It most likely never will; this is not a speed limit.");
        await stop.CancelAsync();
        await task;
    }
}
