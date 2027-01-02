namespace WindowsTopBar;

// All times are monotonic milliseconds. Only the UI thread mutates this state.
internal sealed class CodexActivity
{
    private const int StopGrace = 500;
    private const int RememberEnded = 60_000;
    private const int StaleAfter = 2 * 60 * 60 * 1000;
    private sealed record Active(string Turn, long Expires, long? StopAt = null)
    {
        public long Deadline => Math.Min(StopAt ?? long.MaxValue, Expires);
    }
    private readonly Dictionary<string, Active> _sessions = [];
    private readonly Dictionary<(string Session, string? Turn), long> _ended = [];
    private CodexGlyph? _result;
    private long _resultUntil;
    private int _previousCount;
    public event Action<long>? TurnEnded;

    public NotchCodexStatus? Status(double speed) =>
        _result == null && _sessions.Count == 0 ? null :
        new(_result ?? CodexGlyph.Working, _sessions.Count, false, speed, _previousCount);

    public long? NextDeadline
    {
        get
        {
            var next = _result == null ? long.MaxValue : _resultUntil;
            foreach (var active in _sessions.Values) next = Math.Min(next, active.Deadline);
            foreach (var until in _ended.Values) next = Math.Min(next, until);
            return next == long.MaxValue ? null : next;
        }
    }

    public void Receive(CodexSignal signal, long now)
    {
        var (name, session, turn) = signal;
        _sessions.TryGetValue(session, out var active);
        if (name == "SessionEnd")
        {
            if (active != null) Retire(session, active, now);
            // SessionEnd is synchronous and can overtake a final asynchronous submit.
            _ended[(session, null)] = now + 2000;
            return;
        }
        if (turn == null || _ended.GetValueOrDefault((session, turn)) > now ||
            _ended.GetValueOrDefault((session, null)) > now) return;
        if (name == "UserPromptSubmit")
        {
            if (active?.Turn == turn) return;
            if (active != null) Retire(session, active, now);
            if (_sessions.Count == 0) _result = null;
            _sessions[session] = new Active(turn, now + StaleAfter);
        }
        else if (active?.Turn != turn)
        {
            // An asynchronous terminal event can arrive before its submit, or after a newer turn.
            _ended[(session, turn)] = now + RememberEnded;
        }
        else if (name == "Interrupt")
        {
            Retire(session, active, now);
            _result = CodexGlyph.Stopped;
            _resultUntil = now + NotchCodexStatus.StopMilliseconds;
            TurnEnded?.Invoke(now);
        }
        else if (name == "Stop" && active.StopAt == null)
        {
            // Give a competing interrupt, continuation or session end time to supersede Stop.
            _sessions[session] = active with { StopAt = now + StopGrace };
        }
    }

    public void Advance(long now)
    {
        if (now >= _resultUntil) _result = null;
        foreach (var (key, until) in _ended)
            if (now >= until) _ended.Remove(key);
        foreach (var (session, active) in _sessions)
        {
            if (now < active.Deadline) continue;
            if (active.StopAt is long stop && stop < active.Expires && now < stop + NotchCodexStatus.ResultMilliseconds)
            {
                // Coalesce closely spaced completions without changing the number under the check.
                if (_result != CodexGlyph.Done) _previousCount = _sessions.Count;
                _result = CodexGlyph.Done;
                _resultUntil = Math.Max(_resultUntil, stop + NotchCodexStatus.ResultMilliseconds);
                TurnEnded?.Invoke(now);
            }
            Retire(session, active, now);
        }
    }

    private void Retire(string session, Active active, long now)
    {
        _sessions.Remove(session);
        _ended[(session, active.Turn)] = now + RememberEnded;
    }
}
