using TypeD.Components;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Providers.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Code.Game;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Engine.Graphics;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;

namespace TypeDCore.Components
{
    /// <summary>
    /// Represents a template for game components, providing initialization and filtering logic specific to game-related
    /// entities.
    /// </summary>
    /// <remarks>This class is designed to be used as a base for creating game component templates. It
    /// provides functionality to initialize the component and apply filtering rules to exclude certain types of child
    /// components, such as <see cref="Drawable"/> and <see cref="Entity"/>.</remarks>
    public class GameComponentTemplate : ComponentTemplate<GameCode>
    {
        // Functions
        /// <summary>
        /// Filters out specific types from the children collection during processing.
        /// </summary>
        /// <remarks>This method excludes types derived from <see cref="Drawable"/> and <see cref="Entity"/>
        /// from the children collection by appending their fully qualified names to the filter's
        /// exclusion list.</remarks>
        /// <param name="filter">The <see cref="FilterHelper"/> instance used to apply exclusion rules.</param>
        public override void ChildrenFilter(FilterHelper filter)
        {
            filter.Exclude += $"{typeof(Drawable).FullName};";
            filter.Exclude += $"{typeof(Entity).FullName};";
            filter.Include += $"{typeof(Logic).FullName};";
            filter.Include += $"{typeof(Scene).FullName};";
            filter.Include += $"{typeof(Window).FullName};";
            // The move, paste and drop rules only look at Filters
            filter.Filters += $"{typeof(Window).FullName};";
            AddServiceFilters(filter);
        }

        internal static bool AddServiceFilters(FilterHelper filter)
        {
            var provider = ViewModelBase.ResourceModel?.Get<IComponentProvider>();
            var services = provider?.GetBaseTypeComponents().Where(c => c.Template is IGameServiceTemplate).ToList();
            if (services == null || services.Count == 0)
                return false;
            foreach (var service in services)
                filter.Filters += $"{service.FullName};";
            return true;
        }

        /// <summary>
        /// Allows at most one child of each scene or service type.
        /// </summary>
        /// <param name="child">The component that would be added.</param>
        /// <returns><see langword="false"/> if the game already has a child of the same scene or service type; otherwise, <see langword="true"/>.</returns>
        public override bool CanAddChild(Component child)
        {
            if (!base.CanAddChild(child))
                return false;
            if (child.Template is IGameServiceTemplate)
                return !HasServiceInBases(Component, child.RootBaseComponent.FullName)
                    && !Component.Children.Any(existing => !existing.Removed && existing.RootBaseComponent.FullName == child.RootBaseComponent.FullName);
            if (!child.IsBasedOn(typeof(Scene)))
                return true;
            return !Component.Children.Any(existing => !existing.Removed && existing.FullName == child.FullName);
        }

        internal static bool HasServiceInBases(Component game, string serviceType)
        {
            for (var parent = game.BaseInheritedComponent; parent != null; parent = parent.BaseInheritedComponent)
                if (parent.Children.Any(child => !child.Removed && child.Template is IGameServiceTemplate
                    && child.RootBaseComponent.FullName == serviceType))
                    return true;
            return false;
        }
    }
}
