using TypeD.Commands;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Interfaces;

namespace TypeDCore.Commands
{
    internal class ChangePropertyCommand : CustomCommand<ChangePropertyCommandData>, IDisposable
    {
        private IHookModel HookModel { get; set; }
        private ISaveModel SaveModel { get; set; }
        private IProjectModel ProjectModel { get; set; }
        private ICommandHistoryModel CommandHistoryModel { get; set; }
        private INodeSelectionModel NodeSelectionModel { get; set; }
        private readonly IDisposable Registration;

        public ChangePropertyCommand(IResourceModel resourceModel) : base(resourceModel)
        {
            HookModel = resourceModel.Get<IHookModel>();
            SaveModel = resourceModel.Get<ISaveModel>();
            ProjectModel = resourceModel.Get<IProjectModel>();
            CommandHistoryModel = resourceModel.Get<ICommandHistoryModel>();
            NodeSelectionModel = resourceModel.Get<INodeSelectionModel>();
            Registration = resourceModel.Get<IEditorCommandRegistry>().Register(
                "component.change-property",
                "Change property",
                "Change a property on the opened component.",
                "global",
                string.Empty,
                this);
        }

        public void Dispose() => Registration.Dispose();

        public override bool CanExecute(ChangePropertyCommandData parameter)
        {
            return parameter?.Project != null
                && (parameter.Component ?? NodeSelectionModel.SelectedNode) is { ReadOnly: false }
                && parameter.Property != null
                && !(parameter.Component ?? NodeSelectionModel.SelectedNode).IsPropertyReadOnly(parameter.Property)
                && (parameter.AdditionalChanges == null || parameter.AdditionalChanges.All(change =>
                    change != null && change.Project == parameter.Project && change.Component is { ReadOnly: false, Removed: false }
                    && change.Property != null && !change.Component.IsPropertyReadOnly(change.Property)
                    && change.Component.Properties.Contains(change.Property)
                    && change.AdditionalChanges == null && !change.ApplyToSelection))
                && (parameter.AdditionalChanges == null || (!parameter.ApplyToSelection
                    && (parameter.Component ?? NodeSelectionModel.SelectedNode) is { Removed: false } owner
                    && owner.Properties.Contains(parameter.Property)
                    && parameter.AdditionalChanges.Select(change => change.Property)
                        .Append(parameter.Property).Distinct(ReferenceEqualityComparer.Instance).Count() == parameter.AdditionalChanges.Count + 1));
        }

        public override void Execute(ChangePropertyCommandData parameter)
        {
            var property = parameter.Property;
            var component = parameter.Component ?? NodeSelectionModel.SelectedNode;
            var newValue = parameter.Value;

            var targets = new List<(Component Component, Property Property, object Previous, object Next)> { (component, property, property.Value, newValue) };
            if (parameter.AdditionalChanges != null)
                targets.AddRange(parameter.AdditionalChanges.Select(change => (change.Component, change.Property, change.Property.Value, change.Value)));
            if (parameter.ApplyToSelection)
            {
                foreach (var other in NodeSelectionModel.SelectedNodes.Where(node => !ReferenceEquals(node, component) && !node.ReadOnly))
                {
                    var otherProperty = other.Properties.FirstOrDefault(p => p.Name == property.Name && p.Type == property.Type);
                    if (otherProperty != null && !other.IsPropertyReadOnly(otherProperty))
                        targets.Add((other, otherProperty, otherProperty.Value, newValue));
                }
            }

            targets = targets.Where(target => !Equals(target.Previous, target.Next)).ToList();
            if (targets.Count == 0)
                return;

            foreach (var target in targets)
                ApplyValue(parameter.Project, target.Component, target.Property, target.Next);

            var description = targets.Count == 1
                ? $"Changed {targets[0].Component.Name}.{property.Name} from {FormatValue(targets[0].Previous)} to {FormatValue(newValue)}."
                : parameter.AdditionalChanges != null
                    ? $"Changed {targets.Count} properties together."
                    : $"Changed {property.Name} to {FormatValue(newValue)} on {targets.Count} nodes.";
            CommandHistoryModel.Record(
                "Change property",
                description,
                () => targets.ForEach(target => ApplyValue(parameter.Project, target.Component, target.Property, target.Previous)),
                () => targets.ForEach(target => ApplyValue(parameter.Project, target.Component, target.Property, target.Next)));
        }

        private void ApplyValue(Project project, Component component, Property property, object value)
        {
            property.Value = value;
            HookModel.Shoot(new PropertyChangedHook
            {
                Component = component,
                Property = property
            });

            var componentToSave = component;
            while (componentToSave.ParentComponent != null)
                componentToSave = componentToSave.ParentComponent;

            var context = SaveModel.GetSaveContext<ComponentSaveContext>(project);
            if (!context.Components.Contains(componentToSave))
            {
                context.Components.Add(componentToSave);
                SaveModel.AddSave<ComponentSaveContext>();
                ProjectModel.SaveCode(componentToSave.Template.Code);
            }
        }

        private static string FormatValue(object value) => value?.ToString() ?? "null";
    }
}
