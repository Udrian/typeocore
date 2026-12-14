using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.View.TreeNodes;
using TypeD.ViewModel;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeDCore.ViewModel.Panels
{
    internal sealed class DataPanelViewModel : ViewModelBase, IDisposable
    {
        internal sealed record Row(Component Root, Component Entity, Component Data, string Path);

        private readonly Project _project;
        private readonly IHookModel _hooks;
        private readonly Dictionary<string, Component> _openRoots = new(StringComparer.Ordinal);
        private List<Component> _roots = new();
        private List<Component> _dataTypes = new();
        private string _selectedType;
        private string _selectedNamespace;
        private string _searchText = "";
        private bool _disposed;

        public IReadOnlyList<string> DataTypes { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<string> Namespaces { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<Row> Rows { get; private set; } = Array.Empty<Row>();
        public IReadOnlyList<Property> Columns { get; private set; } = Array.Empty<Property>();
        public Component SelectedDefinition => _dataTypes.FirstOrDefault(component => component.FullName == SelectedType);
        public event Action RowsChanged;
        public event Action<PropertyChangedHook> PropertyChangedInProject;

        public string SelectedType
        {
            get => _selectedType;
            set
            {
                if (_selectedType == value) return;
                _selectedType = value;
                OnPropertyChanged();
                RefreshRows();
            }
        }

        public string SelectedNamespace
        {
            get => _selectedNamespace;
            set
            {
                if (_selectedNamespace == value) return;
                _selectedNamespace = value;
                OnPropertyChanged();
                RefreshRows();
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                value ??= "";
                if (_searchText == value) return;
                _searchText = value;
                OnPropertyChanged();
                RefreshRows();
            }
        }

        public DataPanelViewModel(Project project, IHookModel hooks, Component openedComponent)
        {
            _project = project;
            _hooks = hooks;
            if (openedComponent != null)
                _openRoots[openedComponent.FullName] = openedComponent;
            _hooks.AddHook<ComponentTreeBuiltHook>(TreeBuilt);
            _hooks.AddHook<OpenComponentHook>(ComponentOpened);
            _hooks.AddHook<ComponentFocusHook>(ComponentFocused);
            _hooks.AddHook<CloseComponentHook>(ComponentClosed);
            _hooks.AddHook<ComponentAddedHook>(ComponentAdded);
            _hooks.AddHook<ComponentRemovedHook>(ComponentRemoved);
            _hooks.AddHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
            _hooks.AddHook<ComponentMovedHook>(ComponentMoved);
            _hooks.AddHook<ComponentPropertiesChangedHook>(ComponentPropertiesChanged);
            _hooks.AddHook<PropertyChangedHook>(OnPropertyChangedHook);
            RefreshProject();
        }

        public void Dispose()
        {
            _disposed = true;
            _hooks.RemoveHook<ComponentTreeBuiltHook>(TreeBuilt);
            _hooks.RemoveHook<OpenComponentHook>(ComponentOpened);
            _hooks.RemoveHook<ComponentFocusHook>(ComponentFocused);
            _hooks.RemoveHook<CloseComponentHook>(ComponentClosed);
            _hooks.RemoveHook<ComponentAddedHook>(ComponentAdded);
            _hooks.RemoveHook<ComponentRemovedHook>(ComponentRemoved);
            _hooks.RemoveHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
            _hooks.RemoveHook<ComponentMovedHook>(ComponentMoved);
            _hooks.RemoveHook<ComponentPropertiesChangedHook>(ComponentPropertiesChanged);
            _hooks.RemoveHook<PropertyChangedHook>(OnPropertyChangedHook);
        }

        private void OnUI(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                if (!_disposed) action();
            }
            else
                Dispatcher.UIThread.Post(() => { if (!_disposed) action(); });
        }

        private void TreeBuilt(ComponentTreeBuiltHook hook)
        {
            if (ReferenceEquals(hook.Tree, _project.ComponentTree))
                OnUI(RefreshProject);
        }

        private void ComponentOpened(OpenComponentHook hook)
        {
            if (!ReferenceEquals(hook.Project, _project)) return;
            OnUI(() => { _openRoots[hook.Component.FullName] = hook.Component; RefreshProject(); });
        }

        private void ComponentClosed(CloseComponentHook hook)
        {
            if (!ReferenceEquals(hook.Project, _project)) return;
            OnUI(() => { _openRoots.Remove(hook.Component.FullName); RefreshProject(); });
        }

        private void ComponentFocused(ComponentFocusHook hook)
        {
            if (!hook.Root || !ReferenceEquals(hook.Project, _project) || hook.Component == null) return;
            OnUI(() =>
            {
                if (_openRoots.TryGetValue(hook.Component.FullName, out var current) && ReferenceEquals(current, hook.Component))
                    return;
                _openRoots[hook.Component.FullName] = hook.Component;
                RefreshProject();
            });
        }

        private void ComponentAdded(ComponentAddedHook hook) => Changed(hook.Parent);
        private void ComponentRemoved(ComponentRemovedHook hook) => Changed(hook.Parent);
        private void RemovedStateChanged(ComponentRemovedStateChangedHook hook) => Changed(hook.Parent);
        private void ComponentMoved(ComponentMovedHook hook) => Changed(hook.Parent);
        private void ComponentPropertiesChanged(ComponentPropertiesChangedHook hook) => Changed(hook.Component);

        private void Changed(Component component)
        {
            var root = RootOf(component);
            if (root == null) return;
            OnUI(() =>
            {
                if (!_roots.Any(item => ReferenceEquals(item, root))) return;
                RefreshProject();
            });
        }

        private void OnPropertyChangedHook(PropertyChangedHook hook)
        {
            OnUI(() => PropertyChangedInProject?.Invoke(hook));
        }

        private void RefreshProject()
        {
            _roots = Components(_project.ComponentTree.Nodes)
                .Select(component => _openRoots.TryGetValue(component.FullName, out var open) ? open : component)
                .ToList();
            _dataTypes = _roots.Concat(_roots.SelectMany(Descendants))
                .Where(component => component.IsBasedOn(typeof(EntityData)))
                .GroupBy(component => component.FullName, StringComparer.Ordinal)
                .Select(group => group.First()).ToList();
            DataTypes = _dataTypes.Select(component => component.FullName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            var namespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in _roots)
            {
                var name = root.Namespace;
                while (!string.IsNullOrEmpty(name))
                {
                    namespaces.Add(name);
                    var separator = name.LastIndexOf('.');
                    name = separator < 0 ? null : name.Substring(0, separator);
                }
            }
            Namespaces = namespaces.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            if (_selectedType != null && !DataTypes.Contains(_selectedType)) _selectedType = null;
            if (_selectedNamespace != null && !Namespaces.Contains(_selectedNamespace)) _selectedNamespace = null;
            OnPropertyChanged(nameof(DataTypes));
            OnPropertyChanged(nameof(Namespaces));
            OnPropertyChanged(nameof(SelectedType));
            OnPropertyChanged(nameof(SelectedNamespace));
            RefreshRows();
        }

        public void RefreshRows()
        {
            var type = SelectedDefinition;
            Columns = type?.Properties.Where(property => !property.Hidden && property.Type != null
                && property.Name != "ID" && property.Name != "Name").ToList()
                ?? new List<Property>();
            var rows = new List<Row>();
            if (type != null)
            {
                foreach (var root in _roots)
                    foreach (var child in root.Children)
                        FindRows(root, child, root.FullName, rows);
            }
            var rowsByRoot = rows.GroupBy(row => row.Root.FullName, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
            var query = SearchText.Trim();
            Rows = rows.Where(row => !HasCloserPlacement(row, rowsByRoot) && InNamespace(row.Root))
                .Where(row => string.IsNullOrEmpty(query)
                    || row.Path.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || row.Data.ID?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                    || row.Data.Properties.Any(property => property.Value?.ToString()?.Contains(query, StringComparison.OrdinalIgnoreCase) == true))
                .OrderBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToList();
            RowsChanged?.Invoke();
        }

        private static bool HasCloserPlacement(Row row, Dictionary<string, List<Row>> rowsByRoot)
        {
            for (var ancestor = row.Entity.ParentComponent; ancestor != null && !ReferenceEquals(ancestor, row.Root);
                 ancestor = ancestor.ParentComponent)
            {
                if (rowsByRoot.TryGetValue(ancestor.FullName, out var candidates)
                    && candidates.Any(candidate => !ReferenceEquals(candidate.Root, row.Root)
                        && SamePlacement(row, ancestor, candidate)))
                    return true;
            }
            return false;
        }

        private static bool SamePlacement(Row row, Component ancestor, Row candidate)
        {
            if (string.IsNullOrEmpty(row.Data.ID) || row.Data.ID != candidate.Data.ID
                || row.Data.FullName != candidate.Data.FullName)
                return false;

            var current = row.Entity;
            var other = candidate.Entity;
            while (current != null && other != null
                && !ReferenceEquals(current, ancestor) && !ReferenceEquals(other, candidate.Root))
            {
                if (string.IsNullOrEmpty(current.ID) || current.ID != other.ID || current.FullName != other.FullName)
                    return false;
                current = current.ParentComponent;
                other = other.ParentComponent;
            }
            return ReferenceEquals(current, ancestor) && ReferenceEquals(other, candidate.Root);
        }

        private bool InNamespace(Component root) => string.IsNullOrEmpty(SelectedNamespace)
            || root.Namespace == SelectedNamespace
            || root.Namespace?.StartsWith(SelectedNamespace + ".", StringComparison.Ordinal) == true;

        private void FindRows(Component root, Component component, string parentPath, List<Row> rows)
        {
            if (component.Removed) return;
            var path = $"{parentPath} / {component.Name}";
            if (component.IsBasedOn(typeof(Entity)))
            {
                foreach (var data in component.Children.Where(child => !child.Removed && child.FullName == SelectedType))
                    rows.Add(new Row(root, component, data, $"{path} / {data.Name}"));
            }
            foreach (var child in component.Children)
                FindRows(root, child, path, rows);
        }

        private static IEnumerable<Component> Components(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Item is Component component) yield return component;
                foreach (var child in Components(node.Nodes)) yield return child;
            }
        }

        private static IEnumerable<Component> Descendants(Component component)
        {
            foreach (var child in component.Children)
            {
                yield return child;
                foreach (var descendant in Descendants(child)) yield return descendant;
            }
        }

        private static Component RootOf(Component component)
        {
            while (component?.ParentComponent != null) component = component.ParentComponent;
            return component;
        }
    }
}
