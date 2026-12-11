using System.Diagnostics;

namespace StS2AP.Utils;

/// <summary>A message to put on the notification board.</summary>
/// <param name="Text">BBCode text. Messages with identical text are merged.</param>
/// <param name="Duration">Seconds on screen, including the fade-in but not the fade-out.</param>
/// <param name="Urgent">Shown ahead of every waiting message that is not urgent.</param>
/// <param name="CanSpeedUp">Allowed to leave the screen sooner while other messages are waiting.</param>
/// <param name="StaleAfter">Dropped if still waiting this many seconds after it was last posted.</param>
internal sealed record ToastRequest(
    string Text,
    double Duration,
    bool Urgent = false,
    bool CanSpeedUp = false,
    double? StaleAfter = null
);

/// <summary>One toast to draw this frame, oldest first.</summary>
internal readonly record struct VisibleToast(long Id, string Text, float Opacity);

/// <summary>
/// Decides which notifications are on screen and how long they stay. Holds no Godot state:
/// messages can be posted from network threads, and the UI calls <see cref="Advance"/> every frame.
/// </summary>
internal sealed class NotificationBoard
{
    public const int MaxVisible = 4;

    private const double FadeInSeconds = 0.2;
    private const double FadeOutSeconds = 0.3;

    // A 3-second message takes 1.5 seconds once this many are waiting. A 50-item release
    // clears in about 25 seconds; at 1 second per page the text was too fast to read.
    private const double MaxSpeedUp = 2.0;
    private const int BacklogForMaxSpeedUp = 8;

    private sealed class Toast(long id, ToastRequest request, double postedAt)
    {
        public long Id { get; } = id;
        public ToastRequest Request { get; } = request;
        public double LastPostedAt { get; set; } = postedAt;
        public int Count { get; set; } = 1;
        public double Age { get; set; }

        public double Lifetime => Request.Duration + FadeOutSeconds;

        public string DisplayText =>
            Count > 1 ? $"{Request.Text} [color=#c8c8c8]×{Count}[/color]" : Request.Text;

        public float Opacity
        {
            get
            {
                if (Age < FadeInSeconds)
                    return (float)(Age / FadeInSeconds);
                if (Age > Request.Duration)
                    return (float)Math.Max(0, 1 - (Age - Request.Duration) / FadeOutSeconds);
                return 1;
            }
        }
    }

    private readonly object _gate = new();
    private readonly Func<double> _clock;
    private readonly List<Toast> _visible = new();
    private readonly List<Toast> _waiting = new();
    private double _lastAdvance;
    private long _nextId;

    /// <param name="clock">Seconds from any fixed point; wall clock by default, so game speed and pauses don't matter.</param>
    public NotificationBoard(Func<double>? clock = null)
    {
        _clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        _lastAdvance = _clock();
    }

    public void Post(ToastRequest request)
    {
        lock (_gate)
        {
            double now = _clock();
            Toast? showing = _visible.Find(toast => toast.Request.Text == request.Text);
            if (showing != null)
            {
                showing.Count++;
                showing.LastPostedAt = now;
                // Restart its timer, but don't make a toast that is already readable fade in again.
                showing.Age = Math.Min(showing.Age, FadeInSeconds);
                return;
            }

            Toast? waiting = _waiting.Find(toast => toast.Request.Text == request.Text);
            if (waiting != null)
            {
                waiting.Count++;
                waiting.LastPostedAt = now;
                return;
            }

            _waiting.Add(new Toast(_nextId++, request, now));
        }
    }

    /// <summary>
    /// Moves time forward and returns what should be on screen now. The UI calls this every frame.
    /// Toasts that arrive in the same frame age together and leave together, so a burst
    /// is shown in groups of <see cref="MaxVisible"/> rather than as a rolling feed.
    /// </summary>
    public IReadOnlyList<VisibleToast> Advance()
    {
        // Messages are posted from network threads while the UI reads, so all state is behind the lock.
        lock (_gate)
        {
            double now = _clock();
            double elapsed = now - _lastAdvance;
            _lastAdvance = now;

            // The usual case on almost every frame.
            if (_visible.Count == 0 && _waiting.Count == 0)
                return Array.Empty<VisibleToast>();

            // A click reply that waited too long no longer applies. Measured from the last
            // post, so a reply that keeps being posted stays alive.
            _waiting.RemoveAll(toast =>
                toast.Request.StaleAfter is double limit && now - toast.LastPostedAt > limit
            );

            // While others wait, multiworld chatter ages faster so the backlog clears. Messages
            // that must stay readable (file paths, warnings) always get their full duration.
            double speedUp = SpeedUpFor(_waiting.Count);
            foreach (Toast toast in _visible)
                toast.Age += elapsed * (toast.Request.CanSpeedUp ? speedUp : 1);
            _visible.RemoveAll(toast => toast.Age >= toast.Lifetime);

            // Fill free spots: an urgent message first, otherwise the oldest. A new toast
            // starts at age 0 and fades in from the next frame.
            while (_visible.Count < MaxVisible && _waiting.Count > 0)
            {
                int next = _waiting.FindIndex(toast => toast.Request.Urgent);
                if (next < 0)
                    next = 0;
                _visible.Add(_waiting[next]);
                _waiting.RemoveAt(next);
            }

            // Copies, so the UI never reads the lists outside the lock.
            return _visible.ConvertAll(toast => new VisibleToast(toast.Id, toast.DisplayText, toast.Opacity));
        }
    }

    /// <summary>Drops waiting messages. Toasts already on screen finish normally.</summary>
    public void ClearWaiting()
    {
        lock (_gate)
            _waiting.Clear();
    }

    private static double SpeedUpFor(int backlog) =>
        1 + (MaxSpeedUp - 1) * Math.Min(backlog, BacklogForMaxSpeedUp) / BacklogForMaxSpeedUp;
}
