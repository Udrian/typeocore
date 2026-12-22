using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;

namespace TypeOEngine.Typedeaf.Core.Engine
{
    /// <summary>Creates, stores, and switches between a game's scenes.</summary>
    public class SceneManager : TypeOObject
    {
        /// <summary>Gets the global signal emitted when the active scene changes.</summary>
        [TypeOEvent(Global = true)]
        public EventSignal<SceneChangedEvent> SceneChanged { get; private set; }

        /// <summary>Gets the context associated with this scene manager.</summary>
        [TypeOInject]
        protected Context Context { get; set; }
        [TypeOInject]
        private ILogger Logger { get; set; }

        private Dictionary<Type, Scene> Scenes { get; set; }
        private Game Game { get; set; }
        /// <summary>Gets the currently active scene.</summary>
        public Scene CurrentScene { get; private set; }
        /// <summary>Gets the game's main window.</summary>
        public IWindow Window { get => Game.MainWindow; }
        /// <summary>Gets the game's main canvas.</summary>
        public ICanvas Canvas { get => Game.MainCanvas; }
        /// <summary>Gets the game's content loader.</summary>
        public ContentLoader ContentLoader { get => Game.ContentLoader; }

        internal SceneManager(Game game)
        {
            Game = game;
            Scenes = new Dictionary<Type, Scene>();
        }

        /// <summary>Initializes the scene manager.</summary>
        protected override void Initialize()
        {
        }

        /// <summary>Cleans up the window and scenes owned by this manager.</summary>
        protected override void Cleanup()
        {
            if(Window is TypeOObject typeObject)
                typeObject?.DoCleanup();
            foreach (var scene in Scenes)
            {
                CleanupScene(scene.Value, clearEntities: false);
            }

            //TODO: Should we cleanup Canvas as well?
        }

        /// <summary>Gets an existing scene of the requested type without creating or activating one.</summary>
        /// <remarks>An exact type match takes precedence. Otherwise a single assignable scene is returned,
        /// or the compatible current scene when multiple scenes match. Returns null when no scene can be selected.</remarks>
        public S GetScene<S>() where S : Scene
        {
            return GetScene(typeof(S)) as S;
        }

        /// <summary>Gets an existing scene by type, without creating or activating one.</summary>
        /// <param name="type">The requested scene type.</param>
        /// <returns>The exact match, single assignable match, or compatible current scene for ambiguous matches; otherwise null.</returns>
        public Scene GetScene(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!typeof(Scene).IsAssignableFrom(type))
                throw new ArgumentException("The requested type must derive from Scene.", nameof(type));

            if (Scenes.TryGetValue(type, out var exact))
                return exact;

            Scene match = null;
            foreach (var scene in Scenes.Values)
            {
                if (!type.IsInstanceOfType(scene))
                    continue;
                if (match != null)
                    return Scenes.Values.Contains(CurrentScene) && type.IsInstanceOfType(CurrentScene) ? CurrentScene : null;
                match = scene;
            }
            return match;
        }

        /// <summary>Creates, initializes, and returns a scene of the specified type, or returns the existing scene.</summary>
        /// <remarks>Creation does not activate the scene or call <see cref="Scene.OnEnter"/>.</remarks>
        public Scene CreateScene(Type type)
        {
            if (!Scenes.ContainsKey(type))
            {
                Logger.Log(LogLevel.Debug, $"Creating Scene '{type.FullName}'");
                var scene = Activator.CreateInstance(type) as Scene;
                CreateScene(scene);
            }
            return Scenes[type];
        }

        /// <summary>Creates, initializes, and returns a scene of the specified type, or returns the existing scene.</summary>
        /// <remarks>Creation does not activate the scene or call <see cref="Scene.OnEnter"/>.</remarks>
        public S CreateScene<S>() where S : Scene, new()
        {
            if(!Scenes.ContainsKey(typeof(S)))
            {
                Logger.Log(LogLevel.Debug, $"Creating Scene '{typeof(S).FullName}'");
                var scene = new S();
                CreateScene(scene);
            }
            return Scenes[typeof(S)] as S;
        }

        private void CreateScene(Scene scene)
        {
            Scenes.Add(scene.GetType(), scene);
            scene.DrawStack.DrawWorkers = Context.DrawWorkers;

            if (Window == null)
                Logger.Log(LogLevel.Warning, $"Window have not been instantiated to SceneManager on '{Context.Game.GetType().FullName}'");
            if (Canvas == null)
                Logger.Log(LogLevel.Warning, $"Canvas have not been instantiated to SceneManager on '{Context.Game.GetType().FullName}'");
            if (ContentLoader == null)
                Logger.Log(LogLevel.Warning, $"ContentLoader have not been instantiated to SceneManager on '{Context.Game.GetType().FullName}'");

            scene.Scenes = this;
            scene.Window = Window;
            scene.Canvas = Canvas;
            scene.ContentLoader = ContentLoader;
            try
            {
                Context.InitializeObject(scene);
            }
            catch
            {
                Scenes.Remove(scene.GetType());
                if (Context.ListAllTypeOObjects().Contains(scene))
                    Context.DestroyObject(scene);
                throw;
            }
        }

        /// <summary>
        /// Performs cleanup for each scene in the collection and then removes all scenes.
        /// Does not call OnExit for the current scene. Use SetScene to switch scenes before calling this method if you want to trigger OnExit.
        /// </summary>
        /// <remarks>Calls cleanup on each non-null scene before clearing the collection.</remarks>
        public void ClearScenes()
        {
            foreach (var scene in Scenes)
            {
                CleanupScene(scene.Value, clearEntities: true);
            }
            Scenes.Clear();
        }

        private void CleanupScene(Scene scene, bool clearEntities)
        {
            if (scene == null) return;
            scene.DoCleanup();
            if (clearEntities)
            {
                scene.Entities?.Clear();
                scene.Entities?.Update(0);
            }
            if (scene.Logics?.Initialized == true)
            {
                scene.Logics.DoCleanup();
                Context.DestroyObject(scene.Logics);
            }
            if (clearEntities)
                Context.DestroyObject(scene);
        }

        /// <summary>Activates the scene of the specified type, creating it if needed, and returns it.</summary>
        public Scene SetScene(Type type)
        {
            if (!Scenes.ContainsKey(type))
                CreateScene(type);
            Logger.Log(LogLevel.Debug, $"Switching to Scene '{type.FullName}'");
            var fromScene = CurrentScene;
            var toScene = Scenes[type];
            CurrentScene = toScene;
            fromScene?.OnExit(toScene);
            toScene?.OnEnter(fromScene);
            SceneChanged.Emit(new SceneChangedEvent(fromScene, toScene));

            return Scenes[type];
        }

        /// <summary>Activates a scene of the specified type, creating it if needed, and returns it.</summary>
        public S SetScene<S>() where S : Scene, new()
        {
            if(!Scenes.ContainsKey(typeof(S)))
                CreateScene<S>();
            Logger.Log(LogLevel.Debug, $"Switching to Scene '{typeof(S).FullName}'");
            var fromScene = CurrentScene;
            var toScene = Scenes[typeof(S)];
            CurrentScene = toScene;
            fromScene?.OnExit(toScene);
            toScene?.OnEnter(fromScene);
            SceneChanged.Emit(new SceneChangedEvent(fromScene, toScene));

            return Scenes[typeof(S)] as S;
        }

        /// <summary>Updates the active scene unless it is paused.</summary>
        public virtual void Update(double dt)
        {
            if (CurrentScene != null && !CurrentScene.Pause)
                CurrentScene.Update(dt);
        }

        /// <summary>Draws the active scene to the game's canvas unless it is hidden.</summary>
        public virtual void Draw()
        {
            Canvas?.PreDraw();
            if (CurrentScene != null && !CurrentScene.Hide)
                CurrentScene?.Draw();
            Canvas?.PostDraw();
        }
    }
}
