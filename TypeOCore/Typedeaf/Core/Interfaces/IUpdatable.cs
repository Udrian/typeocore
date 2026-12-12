using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Interfaces
    {
        /// <summary>Defines a component that can be paused and updated over time.</summary>
        public interface IUpdatable
        {
            /// <summary>
            /// Gets or sets a value indicating whether the component is paused.
            /// </summary>
            [TypeOProperty("Gets or sets a value indicating whether the component is paused.", false, Group = "Behavior")]
            public bool Pause { get; set; }

            /// <summary>Pauses updates when an event reaches the input.</summary>
            [TypeOEventHandler("Pause")]
            void PauseUpdates() => Pause = true;

            /// <summary>Resumes updates when an event reaches the input.</summary>
            [TypeOEventHandler("Unpause")]
            void UnpauseUpdates() => Pause = false;

            /// <summary>Updates the component using the elapsed time in seconds.</summary>
            void Update(double dt);
        }
    }
}