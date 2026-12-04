using LaunchDeck.Core.Models;
using LaunchDeck.Core.System;

namespace LaunchDeck.Tests;

public sealed class BootstrapTests
{
    [Fact]
    public void SingleInstanceGuard_BlocksSecondInstance_UntilFirstIsDisposed()
    {
        string mutexName = $@"Local\launchdeck-test-mutex-{Guid.NewGuid():N}";

        using (var first = new SingleInstanceGuard(mutexName))
        {
            Assert.True(first.IsPrimaryInstance);

            using var second = new SingleInstanceGuard(mutexName);
            Assert.False(second.IsPrimaryInstance);
        }

        using var afterDispose = new SingleInstanceGuard(mutexName);
        Assert.True(afterDispose.IsPrimaryInstance);
    }

    [Fact]
    public void DeckToolRegistry_IncludesStickyTasksAndExpectedSpeedDialTools()
    {
        string[] enumNames = Enum.GetNames<DeckToolId>();
        Assert.Contains("StickyTasks", enumNames);
        Assert.Contains(
            DeckToolRegistry.SpeedDialTools,
            t => t.Id == DeckToolId.StickyTasks && t.Label == "Sticky Tasks");
        Assert.Equal(5, DeckToolRegistry.SpeedDialTools.Count);
    }
}
