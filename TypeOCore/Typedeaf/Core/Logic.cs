using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOEngine.Typedeaf.Core
{
    /// <summary>
    /// Represents the base class for implementing logic components that can be updated over time.
    /// </summary>
    /// <remarks>This class provides a foundation for logic components that are associated with an entity and
    /// can be paused or updated. Derived classes must implement the <see cref="Update(double)"/> method to define
    /// specific update behavior.</remarks>
    public abstract class Logic : TypeOObject, IUpdatable, IHasParent
    {
        private sealed class State(bool initiallyActive, Action enter, Action<double> update, Action exit)
        {
            public bool InitiallyActive { get; } = initiallyActive;
            public bool Active { get; set; }
            public Action Enter { get; } = enter;
            public Action<double> Update { get; } = update;
            public Action Exit { get; } = exit;
        }

        private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);
        private bool _statesStopped;

        [TypeOInject]
        private Context RuntimeContext { get; set; }

        private LogicManager ChildLogics;
        private bool ChildrenClosed;
        internal UpdateLoop ChildUpdateLoop { get; set; }

        /// <summary>
        /// Gets or sets the parent entity of the current entity.
        /// </summary>
        public TypeOObject Parent { get; set; }

        /// <summary>
        /// The parents logic manager that owns the logic.
        /// </summary>
        public LogicManager LogicManager { get; internal set; }

        /// <summary>
        /// Gets or sets a value indicating whether the operation is paused.
        /// </summary>
        [TypeOProperty]
        public virtual bool Pause { get; set; }

        /// <summary>Gets the manager for logic children owned by this logic.</summary>
        public LogicManager Logics
        {
            get
            {
                if (ChildrenClosed)
                    throw new InvalidOperationException("The logic's children have been cleaned up.");
                if (ChildLogics == null)
                {
                    if (RuntimeContext == null)
                        throw new InvalidOperationException("The logic must belong to a context before creating children.");
                    ChildLogics = new LogicManager(ChildUpdateLoop, this);
                    RuntimeContext.InitializeObject(ChildLogics, this);
                }
                return ChildLogics;
            }
        }

        /// <summary>Gets the content loader for this logic's game.</summary>
        public ContentLoader ContentLoader => RuntimeContext?.Game?.ContentLoader
            ?? throw new InvalidOperationException("The game content loader is not initialized.");

        internal void CleanupChildren()
        {
            ChildrenClosed = true;
            if (ChildLogics == null) return;
            ChildLogics.DoCleanup();
            RuntimeContext.DestroyObject(ChildLogics);
            ChildLogics = null;
        }


        [TypeOEvent]
        public EventSignal<TypeOEvent> OnActivated { get; private set; }

        /// <summary>Raised after an update of this logic and its active states.</summary>
        [TypeOEvent]
        public EventSignal<TypeOEvent> OnUpdated { get; private set; }

        [TypeOEventHandler]
        public void SetActive()
        {
            LogicManager.Logics.Where(l => l != this).ToList().ForEach(l => l.Pause = true);
            if(Pause)
            {
                Pause = false;
                OnActivated.Emit(new TypeOEvent { Sender = this });
            }
        }

        /// <summary>Registers a named state and its lifecycle callbacks.</summary>
        protected void DefineState(string id, bool initiallyActive, Action enter, Action<double> update, Action exit)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(enter);
            ArgumentNullException.ThrowIfNull(update);
            ArgumentNullException.ThrowIfNull(exit);
            if (!_states.TryAdd(id, new State(initiallyActive, enter, update, exit)))
                throw new InvalidOperationException($"Logic state '{id}' is already defined.");
        }

        private State GetState(string id) =>
            _states.TryGetValue(id, out var state) ? state :
                throw new InvalidOperationException($"Logic state '{id}' is not defined.");

        /// <summary>Gets whether a state is currently active.</summary>
        public bool IsStateActive(string id) => GetState(id).Active;

        /// <summary>Activates a state if it is not already active.</summary>
        public void ActivateState(string id)
        {
            if (_statesStopped)
                throw new InvalidOperationException("Cannot activate a state after the logic has been stopped.");
            var state = GetState(id);
            if (state.Active) return;
            state.Active = true;
            state.Enter();
        }

        /// <summary>Deactivates a state if it is active.</summary>
        public void DeactivateState(string id)
        {
            var state = GetState(id);
            if (!state.Active) return;
            state.Active = false;
            state.Exit();
        }

        /// <summary>Toggles the active status of a state.</summary>
        public void ToggleState(string id)
        {
            if (IsStateActive(id)) DeactivateState(id);
            else ActivateState(id);
        }

        /// <summary>Activates the selected states without affecting other states.</summary>
        [TypeOEventHandler]
        public void ActivateStates(LogicStatesEvent evt) => ApplyStates(evt, ActivateState);

        /// <summary>Deactivates the selected states without affecting other states.</summary>
        [TypeOEventHandler]
        public void DeactivateStates(LogicStatesEvent evt) => ApplyStates(evt, DeactivateState);

        /// <summary>Toggles each selected state once without affecting other states.</summary>
        [TypeOEventHandler]
        public void ToggleStates(LogicStatesEvent evt) => ApplyStates(evt, ToggleState);

        private void ApplyStates(LogicStatesEvent evt, Action<string> action)
        {
            ArgumentNullException.ThrowIfNull(evt);
            ArgumentNullException.ThrowIfNull(evt.States);
            var ids = evt.States.Distinct(StringComparer.Ordinal).ToArray();
            foreach (var id in ids)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(id, nameof(evt.States));
                GetState(id);
            }
            foreach (var id in ids) action(id);
        }

        internal void StartStates()
        {
            foreach (var id in _states.Where(pair => pair.Value.InitiallyActive).Select(pair => pair.Key).ToArray())
            {
                if (_statesStopped) break;
                ActivateState(id);
            }
        }

        internal void UpdateStates(double dt)
        {
            if (_states.Count == 0) return;
            foreach (var state in _states.Values.ToArray())
            {
                if (Pause || _statesStopped) break;
                if (state.Active) state.Update(dt);
            }
        }

        internal void StopStates()
        {
            _statesStopped = true;
            foreach (var id in _states.Keys.ToArray())
                DeactivateState(id);
        }

        /// <summary>
        /// Updates the state of the object based on the elapsed time.
        /// </summary>
        /// <remarks>This method is intended to be overridden in a derived class to implement custom update logic.</remarks>
        /// <param name="dt">The time, in seconds, that has elapsed since the last update. Must be a non-negative value.</param>
        public abstract void Update(double dt);
    }
}
