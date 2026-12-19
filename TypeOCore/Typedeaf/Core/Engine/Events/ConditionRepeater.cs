namespace TypeOEngine.Typedeaf.Core.Engine.Events;

/// <summary>Evaluates a condition when triggered and emits an event if it is true.</summary>
public sealed class ConditionRepeater
{
    private readonly ObjectEvents _events;
    private readonly Func<bool> _evaluate;

    /// <summary>Creates a condition repeater owned by a component's event endpoint.</summary>
    public ConditionRepeater(ObjectEvents events, Func<bool> evaluate)
    {
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
    }

    /// <summary>Raised each time a trigger evaluates the condition as true.</summary>
    public event Action<TypeOEvent> BecameTrue;

    /// <summary>Evaluates the condition and raises the output whenever the result is true.</summary>
    public void Trigger()
    {
        _ = _events.Manager;
        if (_evaluate())
            BecameTrue?.Invoke(new TypeOEvent { Sender = _events.Owner });
    }
}
