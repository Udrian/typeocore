using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Entities
    {
        /// <summary>
        /// Represents an abstract base class for entities within the application, providing core functionality for
        /// managing context, parent-child relationships, and drawable and logic managers.
        /// </summary>
        /// <remarks>The <see cref="Entity"/> class serves as the foundation for all entities in the
        /// application. It provides properties and methods to manage the entity's lifecycle, including initialization,
        /// removal, and interaction with the application's drawing and update systems. Each entity is associated with
        /// a context and can have a parent entity, as well as drawable and logic managers for handling visual and
        /// logical components. This class is designed to be extended by specific entity types, which can override its
        /// behavior as needed. The <see cref="Initialize"/> method sets up the drawable and logic managers, while the 
        /// <see cref="Remove"/> method handles cleanup and removal of the entity from its parent list and  associated
        /// systems.</remarks>
        public class Entity : TypeOObject, IHasEntities, IHasParent
        {
            /// <summary>Gets the signal emitted when a child is initialized.</summary>
            [TypeOEvent]
            public EventSignal<ChildAddedEvent> ChildAdded { get; private set; }

            /// <summary>Gets the signal emitted when a child is cleaned up or destroyed.</summary>
            [TypeOEvent]
            public EventSignal<ChildRemovedEvent> ChildRemoved { get; private set; }

            [TypeOInject]
            internal Context Context { get; set; }

            /// <summary>
            /// Gets or sets the collection of child entities owned by this entity.
            /// </summary>
            public EntityList Entities { get; set; }

            /// <summary>
            /// Gets the parent entity of the current entity.
            /// </summary>
            public TypeOObject Parent { get; internal set; }

            internal EntityList ParentEntityList { get; set; } //TODO: This should change to something else
            private readonly List<EntityData> _data = new();
            private readonly HashSet<Type> _creatingData = new();
            internal IReadOnlyList<EntityData> OwnedData => _data;

            /// <summary>
            /// Gets the draw stack used to manage and render drawable elements.
            /// </summary>
            /// <remarks>The property is read-only for external callers and can only be set
            /// internally. Ensure that the <see cref="DrawStack"/> instance is properly initialized before accessing
            /// it.</remarks>
            public DrawStack DrawStack { get; internal set; }

            /// <summary>
            /// Gets the update loop instance responsible for managing periodic updates.
            /// </summary>
            public UpdateLoop UpdateLoop { get; internal set; }

            /// <summary>
            /// Gets the <see cref="ContentLoader"/> instance used to load content for the application.
            /// </summary>
            public ContentLoader ContentLoader { get; internal set; }

            /// <summary>
            /// Gets the manager responsible for handling a collection of drawable objects.
            /// </summary>
            public DrawableManager<Drawable> Drawables { get; set; }

            /// <summary>
            /// Gets the logic manager responsible for handling application-specific logic operations.
            /// </summary>
            public LogicManager Logics { get; private set; }

            /// <summary>
            /// Initializes a new instance of the Entity class.
            /// </summary>
            public Entity()
            {
            }

            /// <summary>Creates and initializes a separately owned data child.</summary>
            public T CreateData<T>(string id = null) where T : EntityData, new()
                => (T)CreateData(typeof(T), id);

            /// <summary>Creates and initializes one owned data child of the specified exact type.</summary>
            public EntityData CreateData(Type type, string id = null)
            {
                ArgumentNullException.ThrowIfNull(type);
                if (!typeof(EntityData).IsAssignableFrom(type) || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
                    throw new ArgumentException("The data type must be concrete and have a public parameterless constructor.", nameof(type));
                if (_data.Any(data => data.GetType() == type) || _creatingData.Contains(type))
                    throw new InvalidOperationException($"Entity data of type '{type.FullName}' already exists on this entity.");
                if (!string.IsNullOrEmpty(id) && _data.Any(data => data.ID == id))
                    throw new InvalidOperationException($"Entity data with ID '{id}' already exists.");
                if (Context == null || WillBeDeleted)
                    throw new InvalidOperationException("The entity must be active in a context to create data.");

                _creatingData.Add(type);
                try
                {
                    var data = (EntityData)Activator.CreateInstance(type);
                    data.Parent = this;
                    data.ID = id;
                    Context.InitializeObject(data, this);
                    _data.Add(data);
                    return data;
                }
                finally
                {
                    _creatingData.Remove(type);
                }
            }

            /// <summary>Gets the owned data child of the exact type, or null if none exists.</summary>
            public T GetData<T>() where T : EntityData => (T)GetData(typeof(T));

            internal EntityData GetData(Type type) => _data.FirstOrDefault(data => data.GetType() == type);

            /// <summary>Destroys an owned data child.</summary>
            public void DestroyData(EntityData data)
            {
                ArgumentNullException.ThrowIfNull(data);
                if (!_data.Contains(data))
                    throw new InvalidOperationException("The data is not owned by this entity.");
                Context.DestroyObject(data);
            }

            internal void ForgetData(EntityData data) => _data.Remove(data);

            /// <summary>
            /// Initializes the drawable and logic managers for the current context.
            /// </summary>
            /// <remarks>This method sets up the <see cref="DrawableManager{T}"/> and
            /// <see cref="LogicManager"/> instances, associating them with the current context. It ensures that the
            /// necessary objects are initialized and ready for use within the application.</remarks>
            protected override void Initialize()
            {
                Drawables = new DrawableManager<Drawable>(DrawStack, this);
                Context.InitializeObject(Drawables, this);
                Logics = new LogicManager(UpdateLoop, this);
                Context.InitializeObject(Logics, this);
            }

            /// <summary>Cleans up this entity's drawable, logic, and child entities.</summary>
            protected override void Cleanup()
            {
                Drawables?.DoCleanup();
                Logics?.DoCleanup();
                Entities?.Clear();
                Entities?.Update(0);
            }

            /// <summary>
            /// Removes the current entity from its parent entity list and associated systems.
            /// </summary>
            /// <remarks>This method removes the entity from the draw stack, update loop, and any
            /// associated drawable or logic components. It also marks the entity for deletion and enqueues it for
            /// removal from the parent entity list.</remarks>
            public virtual void Remove()
            {
                if (WillBeDeleted)
                {
                    return;
                }

                NotifyCleaningUp();
                for(int i = Drawables.Drawables.Count - 1; i >= 0; i--)
                {
                    Drawables.Destroy(Drawables.Drawables[i]);
                }
                for(int i = Logics.Logics.Count - 1; i >= 0; i--)
                {
                    Logics.Destroy(Logics.Logics[i]);
                }
                DrawStack.Pop(this as IDrawable);
                UpdateLoop.Pop(this as IUpdatable);
                WillBeDeleted = true;
                ParentEntityList.RemoveQueue.Enqueue(this);
            }

            /// <summary>
            /// Gets a value indicating whether the item is marked for deletion.
            /// </summary>
            public bool WillBeDeleted { get; private set; }
        }
    }
}