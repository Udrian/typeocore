using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Engine;

namespace TypeOCoreTest;

public class SceneManagerTests
{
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

    public sealed class FirstScene : Scene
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

    public sealed class SecondScene : Scene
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
        public bool InitializedBeforeActivation { get; private set; }

        protected override void Initialize()
        {
            base.Initialize();
            Scene = UseTypeOverload
                ? (PrecreatedScene)Scenes.CreateScene(typeof(PrecreatedScene))
                : Scenes.CreateScene<PrecreatedScene>();
            Scene.ConfiguredValue = 42;
            InitializedBeforeActivation = Scene.Initialized;
            FirstActivation = UseTypeOverload
                ? Scenes.SetScene(typeof(PrecreatedScene))
                : Scenes.SetScene<PrecreatedScene>();
        }

        protected override void Cleanup() => base.Cleanup();

        public override void Update(double dt)
        {
            Scenes.Update(dt);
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

        protected override void Initialize()
        {
            base.Initialize();
            InitializeCount++;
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
            if (Initialized && Entities != null && Drawables != null && Logics != null)
                ReadyOnEnterCount++;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetSceneInitializesPrecreatedSceneOnce(bool useTypeOverload)
    {
        var typeO = Assert.IsType<TypeO>(TypeO.Create<PrecreatedSceneGame>("precreated-scene-test"));
        var game = Assert.IsType<PrecreatedSceneGame>(typeO.Context.Game);
        game.UseTypeOverload = useTypeOverload;

        typeO.Start();

        Assert.False(game.InitializedBeforeActivation);
        Assert.Same(game.Scene, game.FirstActivation);
        Assert.Same(game.Scene, game.SecondActivation);
        Assert.Equal(1, game.Scene.InitializeCount);
        Assert.Equal(42, game.Scene.ValueAtInitialization);
        Assert.Equal(1, game.Scene.UpdateCount);
        Assert.Equal(2, game.Scene.ReadyOnEnterCount);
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
