namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Global event sent by the <see cref="Game"/> when the game loop has stopped, before the game, services,
    /// hardware and modules are cleaned up.
    /// </summary>
    public class GameExitingEvent : TypeOEvent
    {
    }
}
