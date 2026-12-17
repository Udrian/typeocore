namespace TypeOEngine.Typedeaf.Core.Engine.Events;

/// <summary>Routes events through a pass-through, AND, or OR event gate.</summary>
public sealed class EventRepeater<T> where T : TypeOEvent
{
    private readonly ObjectEvents _events;
    private long _inputAFrame = long.MinValue;
    private long _inputBFrame = long.MinValue;
    private long _outputFrame = long.MinValue;
    private long _selectedFrame = long.MinValue;
    private TypeOEvent _selectedEvent;
    private readonly string _output;

    /// <summary>Gets the repeater behavior.</summary>
    public EventRepeaterMode Mode { get; }
    /// <summary>Raised when the repeater forwards an event.</summary>
    public event Action<T> Repeated;

    /// <summary>Creates a repeater that forwards the triggering event.</summary>
    public EventRepeater(ObjectEvents events, EventRepeaterMode mode) : this(events, mode, null)
    {
    }

    /// <summary>Creates a repeater owned by an initialized TypeO object's event endpoint.</summary>
    /// <param name="events">The owning object's event endpoint.</param>
    /// <param name="mode">The gate behavior.</param>
    /// <param name="output">Null forwards the triggering event; "TypeOEvent" creates one; otherwise selects an input.
    /// AND uses the latest event on the selected input in the frame. OR emits a new TypeOEvent if its first input is not selected.</param>
    public EventRepeater(ObjectEvents events, EventRepeaterMode mode, string output)
    {
        _events = events ?? throw new ArgumentNullException(nameof(events));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        if (output != null && output != "TypeOEvent" &&
            (mode == EventRepeaterMode.PassThrough ? output != "In" : output is not ("A" or "B")))
            throw new ArgumentException($"Output '{output}' is not valid for the {mode} event repeater.", nameof(output));
        Mode = mode;
        _output = output;
    }

    /// <summary>Passes an event of the output type into the named repeater input.</summary>
    public void Accept(string input, T evt) => AcceptEvent(input, evt);

    /// <summary>Passes an event of any payload type into the named repeater input.</summary>
    public void AcceptEvent(string input, TypeOEvent evt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        ArgumentNullException.ThrowIfNull(evt);
        var frame = _events.FrameNumber;
        if (_selectedFrame != frame)
            _selectedEvent = null;
        if (input == _output && (Mode == EventRepeaterMode.PassThrough || _outputFrame != frame))
        {
            _selectedFrame = frame;
            _selectedEvent = evt;
        }
        switch (Mode)
        {
            case EventRepeaterMode.PassThrough when input == "In":
                Repeat(evt, frame);
                return;
            case EventRepeaterMode.Or when input is "A" or "B":
                if (_outputFrame != frame)
                {
                    _outputFrame = frame;
                    Repeat(evt, frame);
                }
                return;
            case EventRepeaterMode.And when input == "A":
                _inputAFrame = frame;
                break;
            case EventRepeaterMode.And when input == "B":
                _inputBFrame = frame;
                break;
            default:
                throw new InvalidOperationException($"Input '{input}' is not valid for the {Mode} event repeater.");
        }

        if (_outputFrame == frame || _inputAFrame != frame || _inputBFrame != frame)
            return;
        _outputFrame = frame;
        Repeat(evt, frame);
    }

    private void Repeat(TypeOEvent triggeringEvent, long frame)
    {
        var output = _output switch
        {
            null => triggeringEvent,
            "TypeOEvent" => new TypeOEvent(),
            _ => _selectedFrame == frame ? _selectedEvent : new TypeOEvent()
        };
        _selectedEvent = null;
        _selectedFrame = long.MinValue;
        if (output is not T typed)
            throw new InvalidOperationException($"Repeater output '{output.GetType().FullName}' is not compatible with '{typeof(T).FullName}'.");
        Repeated?.Invoke(typed);
    }
}

/// <summary>The runtime behavior of an event repeater.</summary>
public enum EventRepeaterMode
{
    /// <summary>Immediately emits an output for each event received on In.</summary>
    PassThrough,
    /// <summary>Emits once per frame after both A and B have received an event.</summary>
    And,
    /// <summary>Emits once per frame when A or B first receives an event.</summary>
    Or
}
