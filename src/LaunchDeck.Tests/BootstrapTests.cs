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
    public void DeckToolRegistry_ExcludesRetiredStickyNote()
    {
        string[] enumNames = Enum.GetNames<DeckToolId>();
        Assert.DoesNotContain(enumNames, n => n.Contains("Sticky", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            DeckToolRegistry.SpeedDialTools,
            t => t.Label.Contains("Sticky", StringComparison.OrdinalIgnoreCase)
              || t.Description.Contains("Sticky", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, DeckToolRegistry.SpeedDialTools.Count);
    }
}
