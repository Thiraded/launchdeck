using System.Text;

namespace LaunchDeck.Core.Logging;

/// <summary>
/// Thread-safe bounded circular log buffer with O(tailBytes) end-seeking file loader.
/// </summary>
public sealed class LogRingBuffer
{
    private readonly int _capacity;
    private readonly LinkedList<string> _lines = new();
    private readonly object _gate = new();

    public int Capacity => _capacity;

    public LogRingBuffer(int capacity = 2000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public void Append(string line)
    {
        lock (_gate)
        {
            _lines.AddLast(line ?? string.Empty);
            while (_lines.Count > _capacity)
            {
                _lines.RemoveFirst();
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _lines.Clear();
        }
    }

    public IReadOnlyList<string> Snapshot()
    {
        lock (_gate)
        {
            return [.. _lines];
        }
    }

    /// <summary>
    /// Reads only the last <paramref name="maxBytes"/> from <paramref name="filePath"/>
    /// and returns up to <paramref name="maxLines"/> trailing lines without reading the entire file.
    /// </summary>
    public static IReadOnlyList<string> LoadTailFromFile(string filePath, int maxLines = 150, int maxBytes = 65536)
    {
        if (!File.Exists(filePath) || maxLines <= 0)
        {
            return [];
        }

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long length = fs.Length;
        if (length == 0)
        {
            return [];
        }

        long startOffset = Math.Max(0, length - maxBytes);
        fs.Seek(startOffset, SeekOrigin.Begin);

        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        if (startOffset > 0)
        {
            // Discard partial line when seeking into the middle of the file.
            _ = reader.ReadLine();
        }

        var tail = new Queue<string>(maxLines + 1);
        while (reader.ReadLine() is string line)
        {
            tail.Enqueue(line);
            if (tail.Count > maxLines)
            {
                tail.Dequeue();
            }
        }

        return [.. tail];
    }
}
