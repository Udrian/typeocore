using TypeD.Code;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;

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

        private List<Component> States()
        {
            var states = Component.Children.Where(child => !child.Removed && child.IsBasedOn(typeof(LogicStateDefinition))).ToList();
            if (states.Any(state => string.IsNullOrWhiteSpace(state.ID)))
                throw new InvalidOperationException("Each logic state requires an identifier.");
            if (states.Select(state => state.ID).Distinct(StringComparer.Ordinal).Count() != states.Count)
                throw new InvalidOperationException("Logic states must have unique identifiers.");
            return states;
        }

        /// <inheritdoc/>
        protected override void TypeDInitializeCode()
        {
            base.TypeDInitializeCode();
            var names = EventGraphMethodNames.States(Component);
            foreach (var state in States())
            {
                var value = state.Properties.FirstOrDefault(property => property.Name == nameof(LogicStateDefinition.InitiallyActive))?.Value;
                if (value != null && value is not bool)
                    throw new InvalidOperationException($"State '{state.Name}' has an invalid initial-active value.");
                var initiallyActive = value is true ? "true" : "false";
                var id = System.Text.Json.JsonSerializer.Serialize(state.ID);
                var name = names[state];
                Writer.AddLine($"DefineState({id}, {initiallyActive}, () => {name}_Enter(), dt => {name}_Update(dt), () => {name}_Exit());");
            }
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
