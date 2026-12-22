using System.Reflection;
using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>The public declaration of a named event signal.</summary>
    public sealed record EventSignalDefinition(PropertyInfo Property, Type EventType, bool Global)
    {
        /// <summary>Gets the property's name, which identifies the signal independently of its payload type.</summary>
        public string Name => Property.Name;
    }

    /// <summary>A named signal automatically bound to its declaring TypeOObject before initialization.</summary>
    public abstract class EventSignal
    {
        internal ObjectEvents Owner { get; private set; }
        internal EventHandlerTable Local { get; } = new();
        internal EventSignalDefinition Definition { get; private set; }
        private string SignalName { get; set; }
        private bool SignalGlobal { get; set; }

        /// <summary>Gets the name of the exposed property.</summary>
        public string Name => SignalName
            ?? throw new InvalidOperationException("Event signals are bound before use.");
        /// <summary>Gets whether the signal is global.</summary>
        public bool Global { get { _ = Name; return SignalGlobal; } }

        internal void Bind(ObjectEvents owner, EventSignalDefinition definition)
        {
            Bind(owner, definition.Name, definition.Global);
            Definition = definition;
        }

        internal void Bind(ObjectEvents owner, string name, bool global)
        {
            if (Owner != null && (!ReferenceEquals(Owner, owner) || Name != name || Global != global))
                throw new InvalidOperationException("An event signal instance cannot be shared between properties or objects.");
            Owner = owner;
            SignalName = name;
            SignalGlobal = global;
        }

        /// <summary>Discovers and validates public, inherited, attributed instance signal properties.</summary>
        public static IReadOnlyList<EventSignalDefinition> GetDefinitions(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            var definitions = new List<EventSignalDefinition>();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                for (var parent = property.DeclaringType.BaseType; parent != null; parent = parent.BaseType)
                {
                    var inherited = parent.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(candidate => candidate.Name == property.Name &&
                            candidate.GetCustomAttribute<TypeOEventAttribute>(inherit: true) != null);
                    if (inherited != null &&
                        property.GetMethod?.GetBaseDefinition() != inherited.GetMethod?.GetBaseDefinition())
                        throw new InvalidOperationException($"Event property '{type.FullName}.{property.Name}' cannot hide an exposed base signal.");
                }
                var attribute = property.GetCustomAttribute<TypeOEventAttribute>(inherit: true);
                if (attribute == null) continue;
                var propertyType = property.PropertyType;
                if (property.GetMethod?.IsPublic != true || property.GetIndexParameters().Length != 0 ||
                    !propertyType.IsGenericType || propertyType.GetGenericTypeDefinition() != typeof(EventSignal<>))
                    throw new InvalidOperationException($"Event property '{type.FullName}.{property.Name}' must have a public getter and type EventSignal<T>.");
                if (definitions.Any(definition => definition.Name == property.Name))
                    throw new InvalidOperationException($"Event property '{type.FullName}.{property.Name}' has an ambiguous name.");
                // Reflection on a derived type omits a base property's private setter.
                var declaredProperty = property.DeclaringType.GetProperty(property.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                definitions.Add(new EventSignalDefinition(declaredProperty, propertyType.GetGenericArguments()[0], attribute.Global));
            }
            return definitions.OrderBy(definition => definition.Name, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>A typed, named signal delivered to direct subscribers or the named global bus.</summary>
    /// <remarks>Signals with different property names are independent even when their payload types match.</remarks>
    public sealed class EventSignal<T> : EventSignal where T : TypeOEvent
    {
        /// <summary>Subscribes to this local signal, or to the same named global signal anywhere in the game.</summary>
        public IDisposable Subscribe(Action<T> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            return Global ? Owner.SubscribeGlobal(Name, handler) : Local.Add(handler, Owner);
        }

        /// <summary>Removes a previously subscribed handler.</summary>
        public bool Unsubscribe(Action<T> handler)
            => Global ? Owner.UnsubscribeGlobal(Name, handler) : Local.Remove(typeof(T), handler, Owner);

        /// <summary>Emits immediately using the property's configured scope.</summary>
        public bool Emit(T evt) => OwnerManager.EmitSignal(this, evt);

        /// <summary>Queues an emission until the next frame; it is dropped if the owner is cleaned up first.</summary>
        public void Queue(T evt) => OwnerManager.QueueSignal(this, evt);

        private EventManager OwnerManager
        {
            get
            {
                _ = Name;
                return Owner.Manager;
            }
        }
    }
}
