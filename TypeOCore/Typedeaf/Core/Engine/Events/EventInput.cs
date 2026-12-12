using System.Linq.Expressions;
using System.Reflection;
using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeOEngine.Typedeaf.Core.Engine.Events
{
    /// <summary>An attributed input method and the payload type it accepts.</summary>
    public sealed record EventInputDefinition(string Name, MethodInfo Method, Type EventType)
    {
        /// <summary>Returns whether an output payload can invoke this input. Parameterless inputs accept any payload.</summary>
        public bool Accepts(Type eventType)
        {
            ArgumentNullException.ThrowIfNull(eventType);
            return EventType == null || EventType.IsAssignableFrom(eventType);
        }

        internal Action<TypeOEvent> Bind(TypeOObject owner)
        {
            if (EventType == null)
            {
                var handler = Method.CreateDelegate<Action>(owner);
                return _ => handler();
            }
            var payload = Expression.Parameter(typeof(TypeOEvent), "e");
            var arguments = new Expression[] { Expression.Convert(payload, EventType) };
            var call = Expression.Call(Expression.Convert(Expression.Constant(owner), Method.DeclaringType), Method, arguments);
            var invoke = Expression.Lambda<Action<TypeOEvent>>(call, payload).Compile();
            return evt =>
            {
                if (!Accepts(evt.GetType()))
                    throw new InvalidOperationException($"Event input '{owner.GetType().FullName}.{Name}' does not accept '{evt.GetType().FullName}'.");
                invoke(evt);
            };
        }
    }

    /// <summary>Discovers public attributed methods, including implementations of attributed interface methods.</summary>
    public static class EventInput
    {
        /// <summary>Gets uniquely named, validated event inputs exposed by a type.</summary>
        public static IReadOnlyList<EventInputDefinition> GetDefinitions(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            var inputs = new Dictionary<string, (EventInputDefinition Definition, MethodInfo Implementation)>(StringComparer.Ordinal);
            void Add(MethodInfo method, MethodInfo implementation, TypeOEventHandlerAttribute attribute)
            {
                var name = attribute.Name ?? method.Name;
                var parameters = method.GetParameters();
                if (string.IsNullOrWhiteSpace(name) || method.IsStatic || !method.IsPublic || method.ContainsGenericParameters ||
                    method.ReturnType != typeof(void) || parameters.Length > 1 ||
                    (parameters.Length == 1 && !typeof(TypeOEvent).IsAssignableFrom(parameters[0].ParameterType)))
                    throw new InvalidOperationException($"Event input '{type.FullName}.{method.Name}' must be a public instance void method with no parameters or one TypeOEvent payload.");
                if (inputs.TryGetValue(name, out var existing))
                {
                    if (existing.Implementation == implementation) return;
                    throw new InvalidOperationException($"Event input '{type.FullName}.{name}' has an ambiguous name.");
                }
                inputs.Add(name, (new EventInputDefinition(name, method,
                    parameters.Length == 0 ? null : parameters[0].ParameterType), implementation));
            }
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                var attribute = method.GetCustomAttribute<TypeOEventHandlerAttribute>(inherit: true);
                if (attribute != null) Add(method, method, attribute);
            }
            foreach (var contract in type.GetInterfaces().OrderBy(contract => contract.FullName, StringComparer.Ordinal))
            {
                if (type.IsInterface)
                {
                    foreach (var method in contract.GetMethods())
                    {
                        var attribute = method.GetCustomAttribute<TypeOEventHandlerAttribute>(inherit: true);
                        if (attribute != null) Add(method, method, attribute);
                    }
                    continue;
                }
                var map = type.GetInterfaceMap(contract);
                for (var index = 0; index < map.InterfaceMethods.Length; index++)
                {
                    var method = map.InterfaceMethods[index];
                    var attribute = method.GetCustomAttribute<TypeOEventHandlerAttribute>(inherit: true);
                    if (attribute == null) continue;
                    var implementation = map.TargetMethods[index];
                    if (inputs.Values.Any(input => !input.Definition.Method.DeclaringType.IsInterface &&
                        input.Implementation == implementation)) continue;
                    Add(method, implementation, attribute);
                }
            }
            return inputs.Values.Select(input => input.Definition).OrderBy(input => input.Name, StringComparer.Ordinal).ToList();
        }
    }
}
