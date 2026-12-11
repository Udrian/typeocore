using System;
using System.Collections.Generic;
using System.Linq;
using TypeD.Commands;
using TypeD.ViewModel;
using TypeD.Models.Interfaces;
using TypeDCore.Commands.Data;
using TypeD.Helpers;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Commands
{
    internal class AddNodeCommand : CustomCommand<AddNodeCommandData>, IDisposable
    {
        // Models
        IComponentModel ComponentModel { get; set; }
        ICommandHistoryModel CommandHistoryModel { get; set; }
        INodeSelectionModel NodeSelectionModel { get; set; }
        private readonly IDisposable Registration;

        // Constructors
        public AddNodeCommand(IResourceModel resourceModel) : base(resourceModel)
        {
            ComponentModel = ResourceModel.Get<IComponentModel>();
            CommandHistoryModel = ResourceModel.Get<ICommandHistoryModel>();
            NodeSelectionModel = ResourceModel.Get<INodeSelectionModel>();
            Registration = ResourceModel.Get<IEditorCommandRegistry>().Register(
                "node.add-child",
                "Add child node",
                "Add a child node to the selected node.",
                "global",
                "Ctrl+Shift+A",
                this,
                () => new AddNodeCommandData { Project = NodeSelectionModel.Project });
        }

        public void Dispose() => Registration.Dispose();

        public override bool CanExecute(AddNodeCommandData parameter)
        {
            return parameter?.Project != null && GetParents(parameter).Count > 0;
        }

        private List<TypeD.Models.Data.Component> GetParents(AddNodeCommandData parameter)
        {
            var selected = NodeSelectionModel.SelectedNodes.ToList();
            if (parameter.Node != null && !selected.Contains(parameter.Node))
                selected = new List<TypeD.Models.Data.Component> { parameter.Node };
            if (selected.Count == 0 && NodeSelectionModel.SelectedNode != null)
                selected.Add(NodeSelectionModel.SelectedNode);
            return selected.Where(node => !node.ReadOnly && !node.Removed && node.Template?.CanHaveChildren != false).ToList();
        }

        public override async void Execute(AddNodeCommandData parameter)
        {
            var parents = GetParents(parameter);
            var primary = parameter.Node ?? NodeSelectionModel.SelectedNode;
            var parentComponent = primary != null && parents.Contains(primary) ? primary : parents.FirstOrDefault();
            if (parentComponent == null)
                return;

            var excludeComponent = parentComponent;
            while(excludeComponent.ParentComponent != null)
            {
                excludeComponent = excludeComponent.ParentComponent;
            }

            var nameFilter = new FilterHelper { Exclude = $"{excludeComponent.FullName};" };
            var typeFilter = new FilterHelper { ExactMatch = true, Exclude = $"{typeof(Game).FullName};{typeof(TypeOEngine.Typedeaf.Core.Scene).FullName};{typeof(TypeOEngine.Typedeaf.Core.Engine.Graphics.Window).FullName};{typeof(TypeOEngine.Typedeaf.Core.Engine.DrawStack).FullName};" };
            parentComponent.Template.ChildrenFilter(typeFilter);
            var selected = await ResourceModel.Get<IEditorDialogModel>().SelectComponentAsync(parameter.Project, typeFilter, nameFilter, true);
            if (selected != null)
            {
                var undoActions = new List<Action>();
                var redoActions = new List<Action>();
                foreach (var parent in parents)
                {
                    var filter = new TypeD.Helpers.FilterHelper();
                    parent.Template?.ChildrenFilter(filter);
                    if (!ReferenceEquals(parent, parentComponent)
                        && !(filter.Filters ?? string.Empty).Contains($"{selected.RootBaseComponent.FullName};"))
                        continue;
                    if (parent.Template?.CanAddChild(selected) == false)
                        continue;

                    var previousChildren = new HashSet<TypeD.Models.Data.Component>(parent.Children);
                    ComponentModel.Add(parameter.Project, parent, selected);
                    var addedComponent = parent.Children.LastOrDefault(child => !previousChildren.Contains(child));
                    if (addedComponent == null)
                        throw new InvalidOperationException("The selected component was not added to its parent.");

                    var addedParent = parent;
                    undoActions.Add(() => ComponentModel.Remove(parameter.Project, addedComponent));
                    redoActions.Add(() => ComponentModel.AddExisting(parameter.Project, addedParent, addedComponent));
                }

                if (undoActions.Count == 0)
                    return;

                undoActions.Reverse();
                CommandHistoryModel.Record(
                    "Add node",
                    undoActions.Count == 1
                        ? $"Added {selected.FullName} to {parentComponent.FullName}."
                        : $"Added {selected.FullName} to {undoActions.Count} nodes.",
                    () => undoActions.ForEach(action => action()),
                    () => redoActions.ForEach(action => action()));
            }
        }
    }
}
