using System.Collections.Generic;
using TypeD.Models.Data;

namespace TypeDCore.Components
{
    /// <summary>Provides game initialization code for a service configuration node.</summary>
    public interface IGameServiceTemplate
    {
        /// <summary>Produces initialization statements for the configured service.</summary>
        IEnumerable<string> GetInitializationCode(Component component, string serviceExpression);
    }

    /// <summary>Provides an optional per-signal filter for a service node in an event graph.</summary>
    public interface IServiceEventFilter
    {
        /// <summary>Gets whether the signal supports an alias filter.</summary>
        bool SupportsAliasFilter(string signalName);
        /// <summary>Gets the aliases configured on a game service component.</summary>
        IEnumerable<string> GetAliases(Component component);
        /// <summary>Produces a C# condition matching the event against an alias.</summary>
        string AliasFilterCode(string signalName, string serviceExpression, string eventExpression, string alias);
    }
}
