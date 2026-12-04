using System.Globalization;

namespace LaunchDeck.Core.StickyTasks;

/// <summary>
/// Pure helper methods for evaluating due sticky-task reminders and formatting live countdowns.
/// </summary>
public static class ReminderScheduler
{
    public static IReadOnlyList<StickyTaskItem> GetDueReminders(
        IReadOnlyList<StickyTaskItem> items,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(items);

        return items
            .Where(t => !t.IsCompleted &&
                        !t.ReminderDismissed &&
                        t.RemindAtUtc.HasValue &&
                        t.RemindAtUtc.Value <= utcNow)
            .OrderBy(t => t.RemindAtUtc!.Value)
            .ToList();
    }

    public static string FormatCountdown(DateTimeOffset? remindAtUtc, DateTimeOffset utcNow)
    {
        if (!remindAtUtc.HasValue)
        {
            return string.Empty;
        }

        TimeSpan delta = remindAtUtc.Value - utcNow;
        if (delta > TimeSpan.Zero)
        {
            if (delta.TotalDays >= 1.0)
            {
                int days = (int)delta.TotalDays;
                return string.Create(CultureInfo.InvariantCulture, $"{days}d {delta.Hours:00}:{delta.Minutes:00}:{delta.Seconds:00}");
            }

            if (delta.TotalHours >= 1.0)
            {
                int hours = (int)delta.TotalHours;
                return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{delta.Minutes:00}:{delta.Seconds:00}");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{delta.Minutes:00}:{delta.Seconds:00}");
        }

        TimeSpan overdue = delta.Duration();
        if (overdue.TotalHours >= 1.0)
        {
            int hours = (int)overdue.TotalHours;
            return string.Create(CultureInfo.InvariantCulture, $"Overdue +{hours:00}:{overdue.Minutes:00}:{overdue.Seconds:00}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"Overdue +{overdue.Minutes:00}:{overdue.Seconds:00}");
    }
}
