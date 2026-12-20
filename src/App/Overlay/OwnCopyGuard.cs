namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// Which clipboard change is the Alt overlay's own copy, by the clipboard's change count (GetClipboardSequenceNumber), not by the clock: the price
/// check's clipboard handler skips exactly the changes the overlay's Ctrl+C produced, and any later change is his - his own Ctrl+Alt+C done Alt-first is
/// priced however soon it comes, and the overlay's copy is never priced however late the handler runs (it is queued behind the overlay's own work).
/// Each copy the overlay sends is one range: it marks the count just before it sends (<see cref="Mark"/>, which returns the copy's id); the first change
/// after that count is the copy's - claimed by whoever sees it first (the overlay's wait, or the handler) - and the count after the overlay has read the
/// copied text closes it (<see cref="Settle"/>: a copy that moved the count more than once is skipped whole). Earlier copies keep their ranges (the
/// handler for one copy may run after the next Alt hold's copy has been sent): a range ends where the next copy's begins. A copy whose change has not come
/// within <see cref="WaitFor"/> of its mark claims nothing; his own Ctrl+C ends every wait (<see cref="EndWait"/>, called inside the key hook's callback,
/// so it is in before any clipboard handler can run).
/// Pure numbers (the count and the time are passed in), so the check feeds it numbers and never touches the clipboard.
/// THREADS: safe from any thread (the key hook's, the window's).
/// </summary>
public sealed class OwnCopyGuard
{
    /// <summary>
    /// CLAUDE-CHOICE(own-copy-wait): a copy's change is looked for up to 3 s after it was sent (the overlay itself shows a copy only if it lands within
    /// 400 ms) | IMPLIES: a game stutter that delays its copy past the overlay's wait still never starts a trade search; for 3 s after an Alt over nothing
    /// (no game copy), the first clipboard change made without a hand-typed Ctrl+C - a right-click Copy, another program's own copy or its sent Ctrl+C - is
    /// taken for the overlay's and not priced; his own Ctrl+C typed on the keyboard ends the wait first and is priced (for his sign-off, N4).
    /// </summary>
    public static readonly TimeSpan WaitFor = TimeSpan.FromSeconds(3);

    /// <summary>
    /// CLAUDE-CHOICE(own-copy-ranges-kept): the last 16 copies' ranges are kept | IMPLIES: a price-check handler that runs after up to 15 more Alt holds
    /// still skips the overlay's copy; older ranges are forgotten (a handler that late does not happen: it runs when the window's thread is free).
    /// Two cases it still gets wrong, both needing the game or the window's thread to stall a few hundred ms (for his list): (1) when the next Alt hold
    /// marks before the earlier copy's change has landed, the earlier copy is dropped, so if both copies then land, the second change is priced (one
    /// trade search for the overlay's copy); (2) his own Ctrl+C pressed just before a quick Alt hold's mark, whose copy lands after that mark, is taken
    /// for the overlay's copy and not priced (he copies again).
    /// </summary>
    const int Kept = 16;

    sealed class Copy
    {
        public int Id;
        public uint After;      // the count just before the copy was sent
        public uint? UpTo;      // the last count that is this copy's (known once its change was seen, or the wait ended)
        public bool Closed;     // his own copy ended the wait: the overlay's settle no longer widens it
        public long WaitUntil;  // Environment.TickCount64 until which the first change after After is taken for this copy's
    }

    readonly object _gate = new();
    readonly List<Copy> _copies = [];
    int _nextId;

    /// <summary>The overlay is about to send a copy: the clipboard's count now. Returns the copy's id (for <see cref="Settle"/> / <see cref="Drop"/>).</summary>
    public int Mark(uint countNow, long now)
    {
        lock (_gate)
        {
            // An earlier copy whose change has not come (the count has not moved since its mark) cannot be told from this one: this one takes over its
            // first change. An earlier copy past its wait with nothing seen claims nothing more.
            _copies.RemoveAll(c => c.UpTo is null && (c.After == countNow || now >= c.WaitUntil));
            var copy = new Copy { Id = ++_nextId, After = countNow, WaitUntil = now + (long)WaitFor.TotalMilliseconds };
            _copies.Add(copy);
            if (_copies.Count > Kept) _copies.RemoveAt(0);
            return copy.Id;
        }
    }

    /// <summary>The overlay saw its copy's change and read its text: every count up to <paramref name="countNow"/> since its mark is that copy's (up to the
    /// next copy's mark).</summary>
    public void Settle(int id, uint countNow)
    {
        lock (_gate)
        {
            var at = _copies.FindIndex(c => c.Id == id);
            if (at < 0) return;
            var copy = _copies[at];
            if (copy.Closed) return;
            if (at + 1 < _copies.Count && countNow > _copies[at + 1].After) countNow = _copies[at + 1].After;
            if (countNow <= copy.After) return;
            if (copy.UpTo is not { } u || countNow > u) copy.UpTo = countNow;
        }
    }

    /// <summary>The copy key was not sent: that copy claims nothing.</summary>
    public void Drop(int id)
    {
        lock (_gate) _copies.RemoveAll(c => c.Id == id);
    }

    /// <summary>
    /// His own Ctrl+C (its count taken when the key came, before the game got it): a change after <paramref name="countThen"/> is not any copy's (a range
    /// the overlay's settle had already widened past it is cut back to it). Copies marked after his key are not touched.
    /// </summary>
    public void EndWait(uint countThen)
    {
        lock (_gate)
        {
            foreach (var c in _copies)
            {
                if (c.Closed || countThen < c.After) continue;
                c.Closed = true;
                c.UpTo = c.UpTo is { } u && u < countThen ? u : countThen;
            }
        }
    }

    /// <summary>Whether the clipboard's change at <paramref name="count"/> is one of the overlay's own copies (the price check skips it).</summary>
    public bool IsOwn(uint count, long now)
    {
        lock (_gate)
        {
            for (var i = 0; i < _copies.Count; i++)
            {
                var c = _copies[i];
                var limit = i + 1 < _copies.Count ? _copies[i + 1].After : uint.MaxValue;
                if (count <= c.After || count > limit) continue;
                if (c.UpTo is { } u)
                {
                    if (count <= u) return true;
                    continue;
                }
                if (c.Closed || now >= c.WaitUntil) continue;
                c.UpTo = count; // the first change after the mark: this copy's
                return true;
            }
            return false;
        }
    }
}
