using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeOCoreTest;

public class SceneManagerTests
{
    public sealed class TrackingLogic : Logic
    {
        public int UpdateCount { get; private set; }
        public int CleanupCount { get; private set; }
        public bool ParentReady { get; private set; }
        protected override void Initialize() => ParentReady = Parent != null;
        protected override void Cleanup() => CleanupCount++;
        public override void Update(double dt) => UpdateCount++;
    }

    public sealed class LogicEntity : TypeOEngine.Typedeaf.Core.Entities.Entity
    {
        protected override void Initialize() => base.Initialize();
        protected override void Cleanup() => base.Cleanup();
    }

    public sealed class LogicTestGame : Game
    {
        protected override void Initialize()
        {
            base.Initialize();
            var scene = Scenes.SetScene<FirstScene>();
            var entity = scene.Entities.Create<LogicEntity>("actor");
            var sceneLogic = scene.Logics.Create<TrackingLogic>(id: "movement");
            var entityLogic = (TrackingLogic)entity.Logics.Create(typeof(TrackingLogic), "movement");
            var detached = entity.Logics.Create<TrackingLogic>(pushToUpdateLoop: false, id: "detached");

            Assert.Same(scene, sceneLogic.Parent);
            Assert.Same(entity, entityLogic.Parent);
            Assert.True(sceneLogic.ParentReady);
            Assert.True(entityLogic.ParentReady);
            Assert.Same(sceneLogic, scene.Logics.GetLogicByID<TrackingLogic>(scene.ID + "/movement"));
            Assert.Same(entityLogic, entity.Logics.GetLogicByID<TrackingLogic>(scene.ID + "/actor/movement"));
            scene.UpdateLoop.Update(0);
            scene.UpdateLoop.Update(0.1);
            entityLogic.Pause = true;
            scene.UpdateLoop.Update(0.1);
            Assert.Equal(2, sceneLogic.UpdateCount);
            Assert.Equal(1, entityLogic.UpdateCount);
            Assert.Equal(0, detached.UpdateCount);
            entity.Logics.Destroy(detached);
            Assert.Equal(1, detached.CleanupCount);
            Assert.False(detached.Initialized);
            entity.Remove();
            scene.Entities.ProcessRemovals();
            Assert.Equal(1, entityLogic.CleanupCount);
            Assert.False(entityLogic.Initialized);
            Assert.Empty(entity.Logics.Get<TrackingLogic>());
            scene.Logics.Destroy(sceneLogic);
            Assert.Empty(scene.Logics.Get<TrackingLogic>());
            Assert.Throws<ArgumentException>(() => scene.Logics.Create(typeof(Logic)));
            Exit();
        }

        protected override void Cleanup() => base.Cleanup();
        public override void Update(double dt) { }
        public override void Draw() { }
    }

    [Fact]
    public void LogicCreation_PreservesIdsParentUpdatesAndCleanup()
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<LogicTestGame>("logic-test"));
        typeO.Start();
    }

    public sealed class SceneTestGame : Game
    {
        public FirstScene First { get; private set; }
        public SecondScene Second { get; private set; }

        protected override void Initialize()
        {
            base.Initialize();
            First = Scenes.SetScene<FirstScene>();
        }

        protected override void Cleanup() => base.Cleanup();

        public override void Update(double dt)
        {
            Scenes.Update(dt);
            Second = Scenes.SetScene<SecondScene>();
            Exit();
        }

        public override void Draw() => Scenes.Draw();
    }

    public abstract class LookupScene : Scene { }

    public sealed class FirstScene : LookupScene
    {
        public int UpdateCount { get; private set; }
        public int DrawCount { get; private set; }
        public Scene ExitedTo { get; private set; }
        public Scene EnteredFrom { get; private set; }

        protected override void Initialize() => base.Initialize();
        protected override void Cleanup() { }
        public override void Update(double dt) => UpdateCount++;
        public override void Draw() => DrawCount++;
        public override void OnExit(Scene to) => ExitedTo = to;
        public override void OnEnter(Scene from) => EnteredFrom = from;
    }

    public sealed class SecondScene : LookupScene
    {
        public int DrawCount { get; private set; }
        public Scene EnteredFrom { get; private set; }

        protected override void Initialize() => base.Initialize();
        protected override void Cleanup() { }
        public override void Update(double dt) { }
        public override void Draw() => DrawCount++;
        public override void OnExit(Scene to) { }
        public override void OnEnter(Scene from) => EnteredFrom = from;
    }

    public sealed class PrecreatedSceneGame : Game
    {
        public bool UseTypeOverload { get; set; }
        public PrecreatedScene Scene { get; private set; }
        public Scene FirstActivation { get; private set; }
        public Scene SecondActivation { get; private set; }
        public Scene RecreatedScene { get; private set; }
        public bool InitializedBeforeActivation { get; private set; }
        public bool InactiveBeforeActivation { get; private set; }
        public Scene CurrentDuringSecondCreation { get; private set; }
        public bool SecondInitializedBeforeActivation { get; private set; }
        public int EnterCountBeforeActivation { get; private set; }

        protected override void Initialize()
        {
            base.Initialize();
            Scene = UseTypeOverload
                ? (PrecreatedScene)Scenes.CreateScene(typeof(PrecreatedScene))
                : Scenes.CreateScene<PrecreatedScene>();
            InitializedBeforeActivation = Scene.Initialized;
            InactiveBeforeActivation = Scenes.CurrentScene == null;
            EnterCountBeforeActivation = Scene.ReadyOnEnterCount;
            Scene.ConfiguredValue = 42;
            Scene.ClearColor = Color.SkyBlue;
            RecreatedScene = UseTypeOverload
                ? Scenes.CreateScene<PrecreatedScene>()
                : Scenes.CreateScene(typeof(PrecreatedScene));
            FirstActivation = UseTypeOverload
                ? Scenes.SetScene(typeof(PrecreatedScene))
                : Scenes.SetScene<PrecreatedScene>();
        }

        protected override void Cleanup() => base.Cleanup();

        public override void Update(double dt)
        {
            Scenes.Update(dt);
            var second = Scenes.CreateScene<SecondScene>();
            CurrentDuringSecondCreation = Scenes.CurrentScene;
            SecondInitializedBeforeActivation = second.Initialized;
            Scenes.SetScene<SecondScene>();
            SecondActivation = UseTypeOverload
                ? Scenes.SetScene<PrecreatedScene>()
                : Scenes.SetScene(typeof(PrecreatedScene));
            Exit();
        }

        public override void Draw() { }
    }

    public sealed class PrecreatedScene : Scene
    {
        public int ConfiguredValue { get; set; }
        public int ValueAtInitialization { get; private set; }
        public int InitializeCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int ReadyOnEnterCount { get; private set; }
        public List<int> ValuesOnEnter { get; } = new();
        public List<Color> ColorsOnEnter { get; } = new();

        protected override void Initialize()
        {
            base.Initialize();
            InitializeCount++;
            ConfiguredValue = 7;
            ClearColor = Color.Black;
            ValueAtInitialization = ConfiguredValue;
        }

        protected override void Cleanup() { }
        public override void Update(double dt)
        {
            Entities.Update(dt);
            UpdateCount++;
        }

        public override void Draw() { }
        public override void OnExit(Scene to) { }
        public override void OnEnter(Scene from)
        {
            ValuesOnEnter.Add(ConfiguredValue);
            ColorsOnEnter.Add(ClearColor);
            if (Initialized && Entities != null && Drawables != null && Logics != null)
                ReadyOnEnterCount++;
        }
    }

    public sealed class FailingSceneGame : Game
    {
        protected override void Initialize()
        {
            base.Initialize();
            Assert.Throws<InvalidOperationException>(() => Scenes.CreateScene<FailingScene>());
            Assert.Throws<InvalidOperationException>(() => Scenes.SetScene(typeof(FailingScene)));
        }

        protected override void Cleanup() => base.Cleanup();
        public override void Update(double dt) => Exit();
        public override void Draw() { }
    }

    public sealed class FailingScene : Scene
    {
        protected override void Initialize() => throw new InvalidOperationException("Scene initialization failed");
        protected override void Cleanup() { }
        public override void Update(double dt) { }
        public override void Draw() { }
        public override void OnExit(Scene to) { }
        public override void OnEnter(Scene from) { }
    }

    public sealed class HiddenSceneGame : Game
    {
        public FirstScene Scene { get; private set; }
        public int DrawCountWhileHidden { get; private set; }

        protected override void Initialize()
        {
            base.Initialize();
            Scene = Scenes.SetScene<FirstScene>();
        }

        public override void Update(double dt)
        {
            Scene.Hide = true;
            Scenes.Update(dt);
            Scenes.Draw();
            DrawCountWhileHidden = Scene.DrawCount;
            Scene.Hide = false;
            Scenes.Draw();
            Exit();
        }

        public override void Draw() { }
    }

    [Fact]
    public void GetSceneSelectsExistingScenesWithoutCreatingOrActivatingThem()
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<TypeOTest.TestGame>("scene-lookup-test")
            .SetLogger<TypeOTest.TestLogger>(new DefaultLoggerOption()));
        typeO.Start();
        var scenes = typeO.Context.Game.Scenes;
        var count = typeO.Context.ListAllTypeOObjects().Count;

        Assert.Null(scenes.GetScene<FirstScene>());
        Assert.Null(scenes.GetScene<Scene>());
        Assert.Equal(count, typeO.Context.ListAllTypeOObjects().Count);

        var first = scenes.CreateScene<FirstScene>();
        Assert.Same(first, scenes.GetScene<FirstScene>());
        Assert.Same(first, scenes.GetScene<LookupScene>());
        Assert.Same(first, scenes.GetScene<Scene>());
        Assert.Null(scenes.CurrentScene);

        var second = scenes.CreateScene<SecondScene>();
        Assert.Null(scenes.GetScene<LookupScene>());
        Assert.Null(scenes.GetScene<Scene>());
        scenes.SetScene<FirstScene>();
        Assert.Same(first, scenes.GetScene<LookupScene>());
        Assert.Same(first, scenes.GetScene<Scene>());
        Assert.Same(second, scenes.GetScene<SecondScene>());
        Assert.Same(first, scenes.CurrentScene);

        scenes.SetScene<SecondScene>();
        Assert.Same(second, scenes.GetScene<LookupScene>());
        scenes.SetScene<PrecreatedScene>();
        Assert.Null(scenes.GetScene<LookupScene>());
        Assert.Same(scenes.CurrentScene, scenes.GetScene<Scene>());

        scenes.ClearScenes();
        Assert.Null(scenes.GetScene<FirstScene>());
        Assert.Null(scenes.GetScene<Scene>());
        scenes.CreateScene<FirstScene>();
        scenes.CreateScene<SecondScene>();
        Assert.Null(scenes.GetScene<Scene>());
    }

    [Fact]
    public void HiddenSceneContinuesUpdatingAndDrawsWhenShownAgain()
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<HiddenSceneGame>("hidden-scene-test"));

        typeO.Start();

        var game = Assert.IsType<HiddenSceneGame>(typeO.Context.Game);
        Assert.Equal(0, game.DrawCountWhileHidden);
        Assert.Equal(1, game.Scene.UpdateCount);
        Assert.Equal(1, game.Scene.DrawCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateSceneInitializesOnceAndPreservesOverridesOnActivation(bool useTypeOverload)
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<PrecreatedSceneGame>("precreated-scene-test"));
        var game = Assert.IsType<PrecreatedSceneGame>(typeO.Context.Game);
        game.UseTypeOverload = useTypeOverload;

        typeO.Start();

        Assert.True(game.InitializedBeforeActivation);
        Assert.True(game.InactiveBeforeActivation);
        Assert.Same(game.Scene, game.CurrentDuringSecondCreation);
        Assert.True(game.SecondInitializedBeforeActivation);
        Assert.Equal(0, game.EnterCountBeforeActivation);
        Assert.Same(game.Scene, game.RecreatedScene);
        Assert.Same(game.Scene, game.FirstActivation);
        Assert.Same(game.Scene, game.SecondActivation);
        Assert.Equal(1, game.Scene.InitializeCount);
        Assert.Equal(7, game.Scene.ValueAtInitialization);
        Assert.Equal(new[] { 42, 42 }, game.Scene.ValuesOnEnter);
        Assert.Equal(new[] { Color.SkyBlue, Color.SkyBlue }, game.Scene.ColorsOnEnter);
        Assert.Equal(1, game.Scene.UpdateCount);
        Assert.Equal(2, game.Scene.ReadyOnEnterCount);
    }

    [Fact]
    public void FailedSceneInitializationDoesNotLeaveSceneAvailable()
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<FailingSceneGame>("failing-scene-test"));

        typeO.Start();

        Assert.DoesNotContain(typeO.Context.ListAllTypeOObjects(), obj => obj is FailingScene);
    }

    [Fact]
    public void SetSceneInitializesAndNotifiesScenesAcrossTransitions()
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<SceneTestGame>("scene-manager-test"));
        typeO.Start();

        var game = Assert.IsType<SceneTestGame>(typeO.Context.Game);
        Assert.Same(game.Second, game.Scenes.CurrentScene);
        Assert.Equal(1, game.First.UpdateCount);
        Assert.Equal(0, game.First.DrawCount);
        Assert.Same(game.Second, game.First.ExitedTo);
        Assert.Null(game.First.EnteredFrom);
        Assert.Same(game.First, game.Second.EnteredFrom);
        Assert.Equal(1, game.Second.DrawCount);
        Assert.False(game.First.Initialized);
        Assert.False(game.Second.Initialized);
    }
}
