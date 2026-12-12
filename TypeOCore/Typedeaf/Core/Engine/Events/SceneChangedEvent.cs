namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>
    /// Global event sent by the <see cref="SceneManager"/> after switching scenes, once <see cref="Scene.OnExit"/>
    /// and <see cref="Scene.OnEnter"/> have been called.
    /// </summary>
    public class SceneChangedEvent : TypeOEvent
    {
        /// <summary>Gets the previously active scene, or <see langword="null"/> if there was none.</summary>
        public Scene From { get; }

        /// <summary>Gets the newly active scene.</summary>
        public Scene To { get; }

        /// <summary>Initializes a new instance of the <see cref="SceneChangedEvent"/> class.</summary>
        public SceneChangedEvent(Scene from, Scene to)
        {
            From = from;
            To = to;
        }
    }
}
