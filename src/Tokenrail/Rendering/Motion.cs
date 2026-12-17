using System.Windows.Media;
using Tokenrail.Native;

namespace Tokenrail.Rendering;

/// <summary>
/// A damped spring that chases a target. Everything in the sidebar moves with these, so motion
/// keeps its velocity when a target changes mid-flight (hovering ring to ring just redirects it).
/// </summary>
public sealed class Spring
{
    private readonly double _omega, _zeta;

    /// <param name="frequency">Angular frequency (rad/s): higher is snappier.</param>
    /// <param name="dampingRatio">1 settles without overshoot; below 1 overshoots a little (the liquid feel).</param>
    public Spring(double value, double frequency, double dampingRatio, double epsilon = 0.01)
    {
        Value = Target = value;
        _omega = frequency;
        _zeta = dampingRatio;
        Epsilon = epsilon;
    }

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; set; }
    public double Epsilon { get; }

    public bool IsSettled => Math.Abs(Value - Target) < Epsilon && Math.Abs(Velocity) < Epsilon * 10;

    /// <summary>Jump straight to a value (first layout, reduced motion).</summary>
    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    /// <summary>Advances by dt seconds. Returns true while still moving.</summary>
    public bool Step(double dt)
    {
        if (IsSettled)
        {
            Value = Target;
            Velocity = 0;
            return false;
        }
        if (WindowEffects.ReducedMotion && !AnimationLoop.Manual)
        {
            Snap(Target);
            return false;
        }
        // Semi-implicit Euler in small sub-steps: stable for these stiffness values at any frame rate.
        var steps = Math.Max(1, (int)Math.Ceiling(dt / (1 / 240.0)));
        var h = dt / steps;
        for (var i = 0; i < steps; i++)
        {
            var accel = -_omega * _omega * (Value - Target) - 2 * _zeta * _omega * Velocity;
            Velocity += accel * h;
            Value += Velocity * h;
        }
        return true;
    }
}

/// <summary>
/// One frame callback for everything that animates. It only hooks the render loop while some
/// animation is running, so an idle sidebar costs no CPU at all.
/// </summary>
public static class AnimationLoop
{
    private static readonly List<Func<double, bool>> Active = [];
    private static readonly List<Func<double, bool>> Pending = [];
    private static TimeSpan _last;
    private static bool _hooked, _inFrame;

    /// <summary>
    /// Recording the README's pictures: frames advance only through <see cref="Tick"/>, by a fixed
    /// step, so a recording is the same every time and ignores how long each frame takes to save.
    /// Motion plays even when Windows' animation effects are off.
    /// </summary>
    public static bool Manual { get; set; }

    /// <summary>Calls <paramref name="frame"/> every frame with dt (seconds) until it returns false.</summary>
    public static void Run(Func<double, bool> frame)
    {
        if (Active.Contains(frame) || Pending.Contains(frame)) return;
        if (_inFrame) Pending.Add(frame); else Active.Add(frame);
        if (!_hooked && !Manual)
        {
            _hooked = true;
            _last = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    /// <summary>One frame of <paramref name="dt"/> seconds, in <see cref="Manual"/> mode.</summary>
    public static void Tick(double dt) => Advance(dt);

    /// <summary>Nothing is moving.</summary>
    public static bool IsIdle => Active.Count == 0 && Pending.Count == 0;

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (now == _last) return; // WPF can raise Rendering more than once per frame
        var dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((now - _last).TotalSeconds, 1 / 240.0, 1 / 20.0);
        _last = now;
        Advance(dt);
    }

    private static void Advance(double dt)
    {
        _inFrame = true;
        try
        {
            for (var i = Active.Count - 1; i >= 0; i--)
            {
                bool keep;
                try { keep = Active[i](dt); }
                catch (Exception) { keep = false; }
                if (!keep) Active.RemoveAt(i);
            }
        }
        finally
        {
            _inFrame = false;
        }
        Active.AddRange(Pending);
        Pending.Clear();
        if (Active.Count == 0 && _hooked)
        {
            CompositionTarget.Rendering -= OnRendering;
            _hooked = false;
        }
    }
}
