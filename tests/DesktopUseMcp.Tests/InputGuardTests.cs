// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Collections.Concurrent;
using Xunit;

namespace DesktopUseMcp.Tests;

public class InputGuardTests
{
    private sealed class CaptureScope : IDisposable
    {
        public ConcurrentQueue<(ushort Vk, bool Extended)> Keys { get; } = new();
        public ConcurrentQueue<string> Buttons { get; } = new();

        public CaptureScope()
        {
            InputGuard.KeyUpSender = (vk, extended) => Keys.Enqueue((vk, extended));
            InputGuard.MouseUpSender = button => Buttons.Enqueue(button);
            // Clear any state left behind by a previous failed test without touching the real desktop.
            InputGuard.ReleaseAllHeldInputs();
            Keys.Clear();
            Buttons.Clear();
        }

        public void Dispose()
        {
            InputGuard.ReleaseAllHeldInputs();
            InputGuard.KeyUpSender = NativeInput.SendKeyUp;
            InputGuard.MouseUpSender = NativeInput.SendMouseUp;
        }
    }

    [Fact]
    public async Task RunSerializedAsync_SerializesConcurrentOperations()
    {
        int active = 0;
        int maxActive = 0;
        var order = new ConcurrentQueue<int>();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task first = InputGuard.RunSerializedAsync(async () =>
        {
            int current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            order.Enqueue(1);
            firstEntered.TrySetResult();
            await releaseFirst.Task;
            Interlocked.Decrement(ref active);
        });

        await firstEntered.Task;

        Task second = InputGuard.RunSerializedAsync(() =>
        {
            int current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            order.Enqueue(2);
            secondEntered.TrySetResult();
            Interlocked.Decrement(ref active);
            return Task.CompletedTask;
        });

        await Task.Delay(100);
        Assert.False(secondEntered.Task.IsCompleted);
        Assert.Equal(1, Volatile.Read(ref maxActive));

        releaseFirst.TrySetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, maxActive);
        Assert.Equal(new[] { 1, 2 }, order.ToArray());
    }

    [Fact]
    public async Task RunSerialized_ReleasesGateAfterSynchronousAndAsyncExceptions()
    {
        Assert.Throws<InvalidOperationException>(() =>
            InputGuard.RunSerialized(() => throw new InvalidOperationException("boom")));

        bool syncRan = false;
        int syncValue = InputGuard.RunSerialized(() =>
        {
            syncRan = true;
            return 7;
        });
        Assert.True(syncRan);
        Assert.Equal(7, syncValue);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InputGuard.RunSerializedAsync(async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("boom-async");
            }));

        int asyncValue = await InputGuard.RunSerializedAsync(async () =>
        {
            await Task.Yield();
            return 42;
        });
        Assert.Equal(42, asyncValue);
    }

    [Fact]
    public void ReleaseAllHeldInputs_ReleasesTrackedKeysAndMouseButtonsOnce()
    {
        using var scope = new CaptureScope();

        InputGuard.TrackKeyDown(0x11);
        InputGuard.TrackKeyDown(0x5B, extended: true);
        InputGuard.TrackKeyDown("shift");
        InputGuard.TrackMouseDown("left");
        InputGuard.TrackMouseDown("middle");

        InputGuard.TrackKeyUp(0x5B);
        InputGuard.TrackKeyUp("shift");
        InputGuard.TrackMouseUp("middle");

        Assert.True(InputGuard.HasHeldInputs);
        InputGuard.ReleaseAllHeldInputs();

        Assert.False(InputGuard.HasHeldInputs);
        Assert.Equal(new (ushort, bool)[] { (0x11, false) }, scope.Keys.ToArray());
        Assert.Equal(new[] { "left" }, scope.Buttons.ToArray());

        InputGuard.ReleaseAllHeldInputs();
        Assert.Single(scope.Keys);
        Assert.Single(scope.Buttons);
    }

    [Fact]
    public void ReleaseAllHeldInputs_ContinuesWhenOneSenderThrows()
    {
        var releasedKeys = new ConcurrentQueue<ushort>();
        var releasedButtons = new ConcurrentQueue<string>();

        InputGuard.KeyUpSender = (vk, _) =>
        {
            if (vk == 0x11) throw new InvalidOperationException("simulated failure");
            releasedKeys.Enqueue(vk);
        };
        InputGuard.MouseUpSender = button => releasedButtons.Enqueue(button);

        try
        {
            InputGuard.TrackKeyDown(0x10);
            InputGuard.TrackKeyDown(0x11);
            InputGuard.TrackMouseDown("right");

            InputGuard.ReleaseAllHeldInputs();

            Assert.Equal(new ushort[] { 0x10 }, releasedKeys.ToArray());
            Assert.Equal(new[] { "right" }, releasedButtons.ToArray());
            Assert.False(InputGuard.HasHeldInputs);
        }
        finally
        {
            InputGuard.ReleaseAllHeldInputs();
            InputGuard.KeyUpSender = NativeInput.SendKeyUp;
            InputGuard.MouseUpSender = NativeInput.SendMouseUp;
        }
    }

    private static void UpdateMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value)
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                break;
            }
        }
    }
}
