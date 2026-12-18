using TypeD.Code;
using TypeD.Models.Data;

namespace TypeDCore.Code.Logic
{
    /// <summary>Generates the editable lifecycle methods of a logic component.</summary>
    public partial class LogicCode : EventComponentCode
    {
        /// <inheritdoc/>
        public override Type TypeOBaseType => typeof(TypeOEngine.Typedeaf.Core.Logic);

        /// <summary>Creates a code generator for the component.</summary>
        public LogicCode(Component component) : base(component)
        {
        }

        /// <inheritdoc/>
        protected override void InitClass()
        {
            if (IsBaseComponentType)
            {
                AddFunction(new Function("protected virtual void InternalInitialize()", () => { }));
                AddFunction(new Function("protected override void Cleanup()", () => { }));
                AddFunction(new Function("public override void Update(double dt)", () => { }));
            }
            else
            {
                AddFunction(new Function("protected override void InternalInitialize()", () => {
                    Writer.AddLine("base.InternalInitialize();");
                }));
                AddFunction(new Function("protected override void Cleanup()", () => {
                    Writer.AddLine("base.Cleanup();");
                }));
                AddFunction(new Function("public override void Update(double dt)", () => {
                    Writer.AddLine("base.Update(dt);");
                }));
            }
        }
    }
}
