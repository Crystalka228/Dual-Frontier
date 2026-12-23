using System;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>
/// A value that goes from one number to another in a short time. It is a function of the time that it is asked
/// for, and it holds up nothing: whoever changes the target acts on it at once.
/// </summary>
internal struct Transition
{
    /// <summary>
    /// How long a transition of the menu lasts. 0 turns them off: every value is then at its target at once.
    /// </summary>
    public const double Seconds = 0.12;

    private readonly double _length;
    private float _from;
    private double _start;

    /// <param name="value">Where it stands.</param>
    /// <param name="length">How long a way takes, in seconds.</param>
    public Transition(float value, double length)
    {
        _length = length;
        _from = value;
        Target = value;
        _start = double.NegativeInfinity;
    }

    /// <summary>Where it goes, or stands.</summary>
    public float Target { get; private set; }

    /// <summary>Begins a way at <paramref name="now"/>, from where it is by then.</summary>
    public void GoTo(float target, double now) => Go(At(now), target, now);

    /// <summary>Begins a way from a place of its own.</summary>
    public void Go(float from, float target, double now)
    {
        _from = from;
        Target = target;
        _start = now;
    }

    /// <summary>Stands at a place without a way to it.</summary>
    public void Jump(float target) => Go(target, target, double.NegativeInfinity);

    /// <summary>The value at a time: fast first, and slower towards the target.</summary>
    public readonly float At(double now)
    {
        double passed = now - _start;
        if (!(passed < _length))
            return Target;
        float left = 1f - (float)Math.Max(0d, passed / _length);
        return Target + (_from - Target) * left * left * left;
    }

    /// <summary>Whether it is still on its way.</summary>
    public readonly bool Moves(double now) => _from != Target && now - _start < _length;
}
