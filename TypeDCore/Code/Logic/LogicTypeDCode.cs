using TypeD.Code;

namespace TypeDCore.Code.Logic
{
    public partial class LogicCode
    {
        /// <inheritdoc/>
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
