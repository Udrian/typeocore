using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Components
{
    public static partial class CoreComponent
    {
        /// <summary>Creates the base component for TypeO logic types.</summary>
        public static Component LogicComponent()
        {
            return new Component
            {
                ClassName = typeof(Logic).Name,
                Namespace = typeof(Logic).Namespace,
                Template = new LogicComponentTemplate(),
                Icon = "logic.png"
            };
        }
    }
}
