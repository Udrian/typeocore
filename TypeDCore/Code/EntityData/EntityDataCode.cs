using TypeD.Code;
using TypeD.Models.Data;

namespace TypeDCore.Code.EntityData
{
    /// <summary>Generates the source and designer code for entity data components.</summary>
    public class EntityDataCode : EventComponentCode
    {
        /// <inheritdoc />
        public override Type TypeOBaseType => typeof(TypeOEngine.Typedeaf.Core.Entities.EntityData);

        /// <summary>Creates a generator for the given component.</summary>
        public EntityDataCode(Component component) : base(component) { }

        /// <inheritdoc />
        protected override void InitClass()
        {
            if (IsBaseComponentType)
            {
                AddFunction(new Function("protected virtual void InternalInitialize()", () => { }));
            }
            else
            {
                AddFunction(new Function("protected override void InternalInitialize()", () => {
                    Writer.AddLine("base.InternalInitialize();");
                }));
            }
            AddFunction(new Function("protected override void Cleanup()", () => {
                Writer.AddLine("base.Cleanup();");
            }));
        }

        /// <inheritdoc />
        protected override void InitTypeDClass()
        {
            AddFunction(new Function("protected override void Initialize()", () => {
                if (!IsBaseComponentType)
                    Writer.AddLine("base.Initialize();");
                TypeDInitializeCode();
                if (IsBaseComponentType)
                    Writer.AddLine("InternalInitialize();");
            }));
        }
    }
}
