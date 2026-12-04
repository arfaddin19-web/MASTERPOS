using System.Collections.Generic;

namespace MasterPOS.PrintAgent.Core;

/// <summary>
/// The agent-side double-print guard (PRINT-AGENT-PROTOCOL §10.4): the ids
/// this agent has already SPOOLED, persisted as one id per line.
///
/// Ordering rule that gives it its value: a job id is recorded AFTER the
/// spooler handoff and BEFORE the ack. So a crash between print and ack —
/// or an ack that never lands and lets the lease expire — re-offers the job
/// on the next poll, and this store turns that re-offer into "ack Success
/// without printing again". At-least-once delivery (§6.5) becomes
/// at-most-once printing for any agent that kept its file.
///
/// Bounded to the last <see cref="MaxEntries"/> ids: enough to cover any
/// plausible lease/ack outage, small enough to rewrite atomically.
/// </summary>
public sealed class DedupStore
{
    public const int MaxEntries = 500;

    private readonly object _gate = new();
    private readonly string _path;
    private readonly LinkedList<Guid> _order = new();
    private readonly HashSet<Guid> _set = new();

    public DedupStore(string path)
    {
        _path = path;
        if (!File.Exists(path))
            return;
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                if (Guid.TryParse(line.Trim(), out var id) && _set.Add(id))
                    _order.AddLast(id);
            }
            // A long-lived file can exceed the cap (written before a prune
            // window); trim oldest-first on load.
            while (_order.Count > MaxEntries)
            {
                _set.Remove(_order.First!.Value);
                _order.RemoveFirst();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable store = start empty: a lost dedup file risks ONE
            // duplicate print in the rare re-offer case, which beats not
            // printing at all because a log file is locked.
            _order.Clear();
            _set.Clear();
        }
    }

    public bool Contains(Guid id)
    {
        lock (_gate) return _set.Contains(id);
    }

    /// <summary>Records a spooled job and persists the append. Called before
    /// the ack, never after — the file is the memory the ack's retry loop
    /// leans on.</summary>
    public void MarkCompleted(Guid id)
    {
        lock (_gate)
        {
            if (!_set.Add(id))
                return;
            _order.AddLast(id);
            while (_order.Count > MaxEntries)
            {
                _set.Remove(_order.First!.Value);
                _order.RemoveFirst();
            }
            try
            {
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(_path, id + Environment.NewLine);
                // The file grows past the cap between rewrites (each append
                // is one line — rewriting every time would be write-heavy
                // for no benefit); compact when it is clearly over.
                if (_order.Count == MaxEntries && CountLines() > MaxEntries * 2)
                    Rewrite();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // In-memory state still holds for this process lifetime;
                // persistence is best-effort (see ctor note).
            }
        }
    }

    private int CountLines()
    {
        try { return File.Exists(_path) ? File.ReadLines(_path).Count() : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private void Rewrite()
    {
        var tmp = _path + ".tmp";
        File.WriteAllLines(tmp, _order.Select(id => id.ToString()));
        File.Move(tmp, _path, overwrite: true);
    }
}
