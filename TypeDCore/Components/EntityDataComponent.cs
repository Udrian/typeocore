using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeDCore.Components
{
    public static partial class CoreComponent
    {
        /// <summary>Creates the base component for entity data types.</summary>
        public static Component EntityDataComponent()
        {
            return new Component
            {
                ClassName = typeof(EntityData).Name,
                Namespace = typeof(EntityData).Namespace,
                Template = new EntityDataComponentTemplate(),
                Icon = "entitydata.png"
            };
        }
    }
}
