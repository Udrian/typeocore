using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Contents;
using TypeOEngine.Typedeaf.Core.Engine.Hardwares;
using TypeOEngine.Typedeaf.Core.Engine.Hardwares.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Services;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeOCoreTest
{
    public class TypeOTest
    {
        public string GameName { get; set; } = "test";
        public class TestGame : Game
        {
            protected override void Initialize() { base.Initialize(); }
            protected override void Cleanup() { }
            public override void Update(double dt) { Exit(); }
            public override void Draw() { }
        }
        public class TestGameWithServiceHardware : Game
        {
            [TypeOInject]
            public TestServiceWithHardware TestServiceWithHardware { get; set; }
            protected override void Initialize() { base.Initialize(); }
            protected override void Cleanup() { }
            public override void Update(double dt) { Exit(); }
            public override void Draw() { }
        }
        public class TestGameWithService : Game
        {
            [TypeOInject]
            public TestService TestService { get; set; }
            protected override void Initialize() { base.Initialize(); }
            protected override void Cleanup() { }
            public override void Update(double dt) { Exit(); }
            public override void Draw() { }
        }
        public class TestGameWithNamedService : Game
        {
            [TypeOInject("primary")]
            public TestService TestService { get; set; }
            protected override void Initialize() { base.Initialize(); }
            protected override void Cleanup() { }
            public override void Update(double dt) { Exit(); }
            public override void Draw() { }
        }
        public class TestService : Service
        {
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }
        public class TestServiceWithHardware : Service
        {
            [TypeOInject]
            public ITestHardware TestHardware { get; set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }

        }
        public interface ITestHardware : IHardware { }
        public class TestHardware : Hardware, ITestHardware
        {
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }
        public abstract class BaseContent : Content { }
        public class SubContent : BaseContent
        {
            protected override void Cleanup() { }
            protected override void Load(string path) { }
        }
        public class TestModuleOption : ModuleOption { }
        public class TestModule : Module<TestModuleOption>
        {
            public TestModule() : base() { }
            [TypeOInject]
            public TestServiceWithHardware TestService { get; set; }
            [TypeOInject]
            public ITestHardware TestHardware { get; set; }

            protected override void Initialize() { }
            protected override void Cleanup() { }
            protected override void LoadExtensions(TypeO typeO) { }
        }
        public class TestRefModule : Module<TestModuleOption>
        {
            public TestRefModule() : base() { }
            protected override void Initialize() {}
            protected override void Cleanup() { }
            protected override void LoadExtensions(TypeO typeO) { }
        }
        public class TestLogger : Logger
        {
            public LogLevel LogLevel { get; set; }
            public override void Log(LogLevel level, string log) { }

            public override void SetOption(ILoggerOption option) { }

            protected override void Cleanup() { }

            protected override void Initialize() { }
        }

        public class InjectionScene : Scene
        {
            protected override void Cleanup() { }
            public override void Update(double dt) { }
            public override void Draw() { }
            public override void OnEnter(Scene from) { }
            public override void OnExit(Scene to) { }
        }

        public class OtherInjectionScene : InjectionScene
        {
            public Entity CreatedEntity { get; private set; }

            protected override void Initialize()
            {
                base.Initialize();
                CreatedEntity = Entities.Create<Entity>();
            }
        }

        public class AncestorEntity : Entity { }

        public abstract class InjectionBase : TypeOObject
        {
            [TypeOInject]
            private Context Runtime { get; set; }
            [TypeOInject]
            private TestGame Game { get; set; }
            [TypeOInject]
            private InjectionScene Scene { get; set; }
            [TypeOInject]
            private Entity Owner { get; set; }
            [TypeOInject]
            private ILogger Logger { get; set; }
            [TypeOInject]
            private ITestHardware Hardware { get; set; }
            [TypeOInject("primary")]
            protected virtual TestService Service { get; set; }

            public TestService UnmarkedService { get; set; }
            public ILogger UnmarkedLogger { get; set; }
            public bool DependenciesAvailableInInitialize { get; private set; }

            protected override void Initialize()
            {
                DependenciesAvailableInInitialize = Runtime != null && Game != null && Scene != null &&
                    Owner != null && Logger != null && Hardware != null && Service != null;
            }

            public void AssertDependencies(Context context, InjectionScene scene, Entity owner)
            {
                Assert.True(DependenciesAvailableInInitialize);
                Assert.Same(context, Runtime);
                Assert.Same(context.Game, Game);
                Assert.Same(scene, Scene);
                Assert.Same(owner, Owner);
                Assert.Same(context.Logger, Logger);
                Assert.Same(context.Hardwares[typeof(ITestHardware)], Hardware);
                Assert.Same(context.GetService<TestService>("primary"), Service);
                Assert.Null(UnmarkedService);
                Assert.Null(UnmarkedLogger);
            }

            protected override void Cleanup() { }
        }

        public class InjectionObject : InjectionBase
        {
            public int ServiceAssignments { get; private set; }
            protected override TestService Service
            {
                get => base.Service;
                set
                {
                    ServiceAssignments++;
                    base.Service = value;
                }
            }
        }

        public class RequiredInjection<T> : TypeOObject, IHasParent
        {
            [TypeOInject]
            public T Dependency { get; private set; }
            public TypeOObject Parent { get; set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class OptionalInjection : TypeOObject
        {
            [TypeOInject(Optional = true)]
            public Scene Scene { get; private set; }
            [TypeOInject(Optional = true)]
            public Entity Entity { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class ReadOnlyInjection : TypeOObject
        {
            [TypeOInject]
            public Game Dependency => null;
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class StaticInjection : TypeOObject
        {
            [TypeOInject]
            public static Game Dependency { get; set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class IndexerInjection : TypeOObject
        {
            [TypeOInject]
            public Game this[int index] { get => null; set { } }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public interface IDataContract
        {
            int Value { get; set; }
        }

        public class TestEntityData : EntityData, IDataContract
        {
            [TypeOInject]
            public Context Runtime { get; private set; }
            [TypeOInject]
            public Entity Entity { get; private set; }
            public int Value { get; set; }
            public int InitializeCount { get; private set; }
            public int CleanupCount { get; private set; }

            protected override void Initialize()
            {
                Assert.NotNull(Runtime);
                Assert.NotNull(Entity);
                Assert.Contains(Entity, Runtime.ListAllTypeOObjects());
                InitializeCount++;
            }

            protected override void Cleanup() => CleanupCount++;
        }

        public class DataOwner : Entity
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
            public bool DataReadyAtInitialize { get; private set; }

            protected override void Initialize()
            {
                base.Initialize();
                DataReadyAtInitialize = Data.Initialized;
            }

        }

        public class SharedDataLogic : Logic
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
            public bool DataReadyAtInitialize { get; private set; }
            protected override void Initialize() => DataReadyAtInitialize = Data.Initialized;
            protected override void Cleanup() { }
            public override void Update(double dt) { }
        }

        public class UnmanagedDataLogic : Logic
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
            public override void Update(double dt) { }
        }

        public class UnmanagedDataOwner : Entity
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
        }

        public class ThrowingCleanupData : EntityData
        {
            protected override void Initialize() { }
            protected override void Cleanup() => throw new InvalidOperationException("data cleanup failed");
        }

        public class OwnerWithThrowingCleanup : TypeOObject
        {
            [TypeOInject]
            public ThrowingCleanupData Data { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class DataNode : EntityData
        {
            public DataNode Next { get; set; }
            public int CleanupCount { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() => CleanupCount++;
        }

        public class DataGraphOwner : TypeOObject
        {
            private DataNode Head { get; set; }
            public DataNode Alias => Head;
            public void SetHead(DataNode head) => Head = head;
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class FailingSharedDataLogic : Logic
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
            protected override void Initialize() => throw new InvalidOperationException("logic failed");
            protected override void Cleanup() { }
            public override void Update(double dt) { }
        }

        public class InvalidDataOwner : TypeOObject, IHasParent
        {
            [TypeOInject]
            public TestEntityData Data { get; private set; }
            public TypeOObject Parent { get; set; }
            protected override void Initialize() => throw new InvalidOperationException("owner failed");
            protected override void Cleanup() { }
        }

        public class CircularData : EntityData
        {
            [TypeOInject]
            public CircularData Data { get; private set; }
            protected override void Initialize() { }
        }

        public class OptionalEntityData : TypeOObject
        {
            [TypeOInject(Optional = true)]
            public EntityData Data { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
        }

        public class OptionalDataLogic : Logic
        {
            [TypeOInject(Optional = true)]
            public TestEntityData Data { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
            public override void Update(double dt) { }
        }

        public class InterfaceDataLogic : Logic
        {
            [TypeOInject]
            public IDataContract Data { get; private set; }
            protected override void Initialize() { }
            protected override void Cleanup() { }
            public override void Update(double dt) { }
        }

        public class DerivedEntityData : TestEntityData { }

        public class ReentrantEntityData : EntityData
        {
            public string DuplicateError { get; private set; }
            protected override void Initialize()
            {
                try
                {
                    ((Entity)Parent).CreateData<ReentrantEntityData>();
                }
                catch (InvalidOperationException exception)
                {
                    DuplicateError = exception.Message;
                }
            }
        }

        [Fact]
        public void Inject_EntityDataIsInitializedPerOwnerAndSharedWithLogic()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var scene = context.Game.Scenes.CreateScene<InjectionScene>();
            var first = scene.Entities.Create<DataOwner>();
            var second = scene.Entities.Create<DataOwner>();
            var data = first.CreateData<TestEntityData>();
            var logic = first.Logics.Create<SharedDataLogic>(pushToUpdateLoop: false);

            Assert.True(first.DataReadyAtInitialize);
            Assert.True(logic.DataReadyAtInitialize);
            Assert.Same(first, data.Entity);
            Assert.Same(context, data.Runtime);
            Assert.Same(data, logic.Data);
            Assert.NotSame(data, first.Data);
            Assert.NotSame(data, second.Data);
            Assert.Equal(1, data.InitializeCount);
            Assert.Contains(data, context.ListAllTypeOObjects());
            Assert.Throws<InvalidOperationException>(() => context.InitializeObject(first));
            Assert.True(data.Initialized);
            Assert.Contains(first, context.ListAllTypeOObjects());

            first.Logics.Destroy(logic);
            Assert.True(data.Initialized);
            Assert.Equal(0, data.CleanupCount);
            first.Remove();
            scene.Entities.ProcessRemovals();
            Assert.False(data.Initialized);
            Assert.Equal(1, data.CleanupCount);
            Assert.DoesNotContain(data, context.ListAllTypeOObjects());
            Assert.True(second.Data.Initialized);
        }

        [Fact]
        public void EntityDataChildren_AreSeparateAddressableAndCleanedUp()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var scene = context.Game.Scenes.CreateScene<InjectionScene>();
            var owner = scene.Entities.Create<DataOwner>("owner");
            var child = owner.CreateData<TestEntityData>("data");

            Assert.NotSame(owner.Data, child);
            Assert.Same(owner, child.Parent);
            Assert.Same(owner, child.Entity);
            Assert.Same(child, owner.GetData<TestEntityData>());
            Assert.Same(child, context.GetTypeOObjectByID<TestEntityData>($"{scene.ID}/owner/data"));
            Assert.Throws<InvalidOperationException>(() => owner.CreateData<TestEntityData>("other-id"));
            Assert.Throws<InvalidOperationException>(() => owner.CreateData<DerivedEntityData>("data"));
            Assert.Same(child, owner.Logics.Create<SharedDataLogic>(pushToUpdateLoop: false).Data);

            var other = scene.Entities.Create<Entity>("other");
            var otherChild = other.CreateData<TestEntityData>("data");
            var logic = other.Logics.Create<SharedDataLogic>(pushToUpdateLoop: false);
            Assert.Same(otherChild, logic.Data);
            Assert.Same(otherChild, context.GetTypeOObjectByID<TestEntityData>($"{scene.ID}/other/data"));
            Assert.NotSame(child, otherChild);

            owner.DestroyData(child);
            Assert.False(child.Initialized);
            Assert.Equal(1, child.CleanupCount);
            Assert.Null(owner.GetData<TestEntityData>());
            Assert.True(owner.Data.Initialized);

            var replacement = owner.CreateData<TestEntityData>("data");
            owner.Remove();
            scene.Entities.ProcessRemovals();
            Assert.False(replacement.Initialized);
            Assert.Equal(1, replacement.CleanupCount);
            Assert.False(owner.Data.Initialized);
            Assert.True(otherChild.Initialized);
            other.Remove();
            scene.Entities.ProcessRemovals();
            Assert.False(otherChild.Initialized);
        }

        [Fact]
        public void EntityDataChildren_RejectDuplicateTypeDuringInitialization()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var owner = typeO.Context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();

            var data = owner.CreateData<ReentrantEntityData>();

            Assert.Contains("already exists", data.DuplicateError);
            Assert.Same(data, owner.GetData<ReentrantEntityData>());
        }

        [Fact]
        public void Inject_LogicRequiresOwnerDataUnlessOptional()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();
            var error = Assert.Throws<InvalidOperationException>(() => owner.Logics.Create<UnmanagedDataLogic>(pushToUpdateLoop: false));
            Assert.Contains("no available dependency", error.Message);
            Assert.Null(owner.GetData<TestEntityData>());
            Assert.Null(owner.Logics.Create<OptionalDataLogic>(pushToUpdateLoop: false).Data);
        }

        [Fact]
        public void Inject_LogicRejectsInterfaceData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var owner = typeO.Context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();
            owner.CreateData<TestEntityData>();

            var error = Assert.Throws<InvalidOperationException>(() => owner.Logics.Create<InterfaceDataLogic>());

            Assert.Contains("unsupported dependency type", error.Message);
        }

        [Fact]
        public void DestroyObject_DoesNotAutomaticallyCleanLogicData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();
            var data = owner.CreateData<TestEntityData>();
            var logic = owner.Logics.Create<UnmanagedDataLogic>(pushToUpdateLoop: false);

            owner.Logics.Destroy(logic);

            Assert.True(data.Initialized);
            Assert.Contains(data, context.ListAllTypeOObjects());
            context.DestroyObject(data);
            Assert.False(data.Initialized);
            Assert.DoesNotContain(data, context.ListAllTypeOObjects());
        }

        [Fact]
        public void GetData_UsesExactTypeAndLogicUsesCurrentOwnedData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();
            var derived = owner.CreateData<DerivedEntityData>();
            Assert.Null(owner.GetData<TestEntityData>());
            Assert.Same(derived, owner.GetData<DerivedEntityData>());
            var first = owner.CreateData<TestEntityData>();
            var firstLogic = owner.Logics.Create<SharedDataLogic>(pushToUpdateLoop: false);
            owner.Logics.Destroy(firstLogic);
            owner.DestroyData(first);
            var second = owner.CreateData<TestEntityData>();
            var secondLogic = owner.Logics.Create<SharedDataLogic>(pushToUpdateLoop: false);

            Assert.Same(first, firstLogic.Data);
            Assert.Same(second, secondLogic.Data);
            owner.Logics.Destroy(secondLogic);
            Assert.False(first.Initialized);
            Assert.True(second.Initialized);
            owner.DestroyData(second);
            owner.DestroyData(derived);
        }

        [Fact]
        public void DestroyObject_CleansUpAndUnregistersOwnerData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var scene = context.Game.Scenes.CreateScene<InjectionScene>();
            var owner = scene.Entities.Create<UnmanagedDataOwner>();
            var data = owner.Data;

            owner.Remove();
            scene.Entities.ProcessRemovals();

            Assert.False(data.Initialized);
            Assert.Equal(1, data.CleanupCount);
            Assert.DoesNotContain(data, context.ListAllTypeOObjects());
        }

        [Fact]
        public void DestroyObject_CleansPrivateNestedAndRepeatedDataOnce()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = new DataGraphOwner();
            var first = new DataNode();
            var second = new DataNode();
            context.InitializeObject(owner);
            context.InitializeObject(first);
            context.InitializeObject(second);
            owner.SetHead(first);
            first.Next = second;
            second.Next = first;

            context.DestroyObject(owner);

            Assert.Equal(1, first.CleanupCount);
            Assert.Equal(1, second.CleanupCount);
            Assert.DoesNotContain(first, context.ListAllTypeOObjects());
            Assert.DoesNotContain(second, context.ListAllTypeOObjects());
        }

        [Fact]
        public void DestroyObject_RejectsDataFromAnotherContext()
        {
            var first = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            var second = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            first.Start();
            second.Start();
            var data = new DataNode();
            first.Context.InitializeObject(data);

            var error = Assert.Throws<InvalidOperationException>(() => second.Context.DestroyObject(data));

            Assert.Contains("not registered in this context", error.Message);
            Assert.True(data.Initialized);
            first.Context.DestroyObject(data);
        }

        [Fact]
        public void Inject_FailedLogicDoesNotCleanUpSharedData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<DataOwner>();
            var data = owner.CreateData<TestEntityData>();

            var error = Assert.Throws<InvalidOperationException>(() => owner.Logics.Create<FailingSharedDataLogic>());

            Assert.Equal("logic failed", error.Message);
            Assert.True(data.Initialized);
            Assert.Equal(0, data.CleanupCount);
            Assert.Contains(data, context.ListAllTypeOObjects());
        }

        [Fact]
        public void Inject_OptionalAbstractEntityDataCanBeMissing()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var obj = new OptionalEntityData();

            typeO.Context.InitializeObject(obj);

            Assert.True(obj.Initialized);
            Assert.Null(obj.Data);
        }

        [Fact]
        public void Inject_OwnerInitializationFailureDoesNotRollBackCreatedData()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var owner = context.Game.Scenes.CreateScene<InjectionScene>().Entities.Create<Entity>();
            var obj = new InvalidDataOwner { Parent = owner };

            var error = Assert.Throws<InvalidOperationException>(() => context.InitializeObject(obj, owner));

            Assert.Equal("owner failed", error.Message);
            Assert.True(obj.Data.Initialized);
            Assert.Equal(0, obj.Data.CleanupCount);
            Assert.Contains(obj.Data, context.ListAllTypeOObjects());
            Assert.Contains(obj, context.ListAllTypeOObjects());
            context.DestroyObject(obj);
            Assert.False(obj.Data.Initialized);
            Assert.Equal(1, obj.Data.CleanupCount);
            Assert.DoesNotContain(obj.Data, context.ListAllTypeOObjects());
            Assert.DoesNotContain(obj, context.ListAllTypeOObjects());
        }

        [Fact]
        public void Inject_CircularEntityDataFailsExplicitly()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var obj = new RequiredInjection<CircularData>();

            var error = Assert.Throws<InvalidOperationException>(() => typeO.Context.InitializeObject(obj));

            Assert.Contains("circular entity data dependency", error.Message);
            Assert.DoesNotContain(typeO.Context.ListAllTypeOObjects(), value => value is CircularData);
        }

        [Fact]
        public void DestroyObject_ReportsDataCleanupFailure()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var owner = new OwnerWithThrowingCleanup();
            typeO.Context.InitializeObject(owner);

            var error = Assert.Throws<InvalidOperationException>(() => typeO.Context.DestroyObject(owner));

            Assert.Equal("data cleanup failed", error.Message);
            Assert.True(owner.Data.Initialized);
            Assert.Contains(owner.Data, typeO.Context.ListAllTypeOObjects());
        }

        [Theory]
        [InlineData("entity")]
        [InlineData("list")]
        [InlineData("manager")]
        [InlineData("drawable-manager")]
        public void Inject_ResolvesPrivateInheritedPropertiesBeforeInitialize(string source)
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption())
                .AddService<TestService>("primary")
                .AddHardware<ITestHardware, TestHardware>());
            typeO.Start();
            var context = typeO.Context;
            var scene = context.Game.Scenes.CreateScene<InjectionScene>();
            var parent = scene.Entities.Create<Entity>();
            var owner = parent.Entities.Create<Entity>();
            var obj = new InjectionObject();
            TypeOObject from = source switch
            {
                "entity" => owner,
                "list" => owner.Entities,
                "manager" => owner.Logics,
                _ => owner.Drawables
            };

            context.InitializeObject(obj, from);

            obj.AssertDependencies(context, scene, owner);
            Assert.Equal(1, obj.ServiceAssignments);
            Assert.Same(scene, owner.Entities.Scene);
            Assert.Same(owner, owner.Entities.Entity);
        }

        [Fact]
        public void Inject_EntityLookupFindsNearestAssignableAncestorThroughParents()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var scene = context.Game.Scenes.CreateScene<InjectionScene>();
            var root = scene.Entities.Create<AncestorEntity>();
            var nearest = root.Entities.Create<AncestorEntity>();
            var owner = nearest.Entities.Create<Entity>();
            var bridge = new RequiredInjection<Context> { Parent = owner.Logics };
            context.InitializeObject(bridge);
            var typed = new RequiredInjection<AncestorEntity> { Parent = bridge };
            var untyped = new RequiredInjection<Entity> { Parent = owner.Drawables };

            context.InitializeObject(typed);
            context.InitializeObject(untyped);

            Assert.Same(nearest, typed.Dependency);
            Assert.Same(owner, untyped.Dependency);
        }

        [Fact]
        public void Inject_SceneLookupUsesRegisteredTypeAndCurrentSceneInsteadOfSource()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var context = typeO.Context;
            var current = context.Game.Scenes.SetScene<InjectionScene>();
            var other = context.Game.Scenes.CreateScene<OtherInjectionScene>();
            var typed = new RequiredInjection<OtherInjectionScene>();
            var untyped = new RequiredInjection<Scene>();
            var exact = new RequiredInjection<InjectionScene>();

            context.InitializeObject(typed, current.Entities);
            context.InitializeObject(untyped, other.Entities);
            context.InitializeObject(exact);

            Assert.Same(other, typed.Dependency);
            Assert.Same(current, untyped.Dependency);
            Assert.Same(current, exact.Dependency);
            Assert.Same(other, other.Entities.Scene);
            Assert.Same(other.DrawStack, other.CreatedEntity.DrawStack);
            Assert.Same(other.UpdateLoop, other.CreatedEntity.UpdateLoop);
            Assert.Same(other, other.CreatedEntity.Entities.Scene);
        }

        [Theory]
        [InlineData(typeof(RequiredInjection<Scene>), "Scene")]
        [InlineData(typeof(RequiredInjection<Entity>), "Entity")]
        [InlineData(typeof(RequiredInjection<TestService>), "TestService")]
        [InlineData(typeof(RequiredInjection<ITestHardware>), "ITestHardware")]
        [InlineData(typeof(RequiredInjection<string>), "unsupported")]
        [InlineData(typeof(RequiredInjection<TestGameWithService>), "cannot accept")]
        [InlineData(typeof(ReadOnlyInjection), "writable")]
        [InlineData(typeof(StaticInjection), "instance")]
        [InlineData(typeof(IndexerInjection), "index")]
        public void Inject_InvalidDependenciesFailBeforeRegistration(Type type, string reason)
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var obj = Assert.IsAssignableFrom<TypeOObject>(Activator.CreateInstance(type));

            var error = Assert.Throws<InvalidOperationException>(() => typeO.Context.InitializeObject(obj));

            Assert.Contains(reason, error.Message);
            Assert.Contains(type.FullName, error.Message);
            Assert.False(obj.Initialized);
            Assert.DoesNotContain(obj, typeO.Context.ListAllTypeOObjects());
        }

        [Fact]
        public void Inject_OptionalOwnerLinksCanBeMissing()
        {
            var typeO = Assert.IsType<TypeO>(TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption()));
            typeO.Start();
            var obj = new OptionalInjection();

            typeO.Context.InitializeObject(obj);

            Assert.True(obj.Initialized);
            Assert.Null(obj.Scene);
            Assert.Null(obj.Entity);
        }

        [Fact]
        public void AddService()
        {
            var typeO = TypeO.Create<TestGameWithService>(GameName)
                .AddService<TestService>() as TypeO;
            typeO.Start();

            var game = typeO.Context.Game as TestGameWithService;
            Assert.NotNull(game.TestService);
            Assert.IsType<TestService>(game.TestService);
            Assert.NotEmpty(typeO.Context.Services);

            typeO = TypeO.Create<TestGameWithService>(GameName)
                .AddService<TestServiceWithHardware>() as TypeO;
            Assert.Throws<InvalidOperationException>(() => typeO.Start());
        }

        [Fact]
        public void AddServiceWithId_InjectsAndCanBeRetrievedById()
        {
            var typeO = Assert.IsType<TypeO>(
                TypeO.Create<TestGameWithNamedService>(GameName).AddService<TestService>("primary"));

            typeO.Start();

            var game = Assert.IsType<TestGameWithNamedService>(typeO.Context.Game);
            Assert.NotNull(game.TestService);
            Assert.Same(game.TestService, typeO.Context.GetService<TestService>("primary"));
            Assert.Null(typeO.Context.GetService<TestService>());
            Assert.Null(typeO.Context.GetService<TestService>("missing"));
        }

        [Fact]
        public void AddHardware()
        {
            var typeO = TypeO.Create<TestGameWithServiceHardware>(GameName)
                .AddHardware<ITestHardware, TestHardware>()
                .AddService<TestServiceWithHardware>() as TypeO;
            typeO.Start();

            var game = typeO.Context.Game as TestGameWithServiceHardware;
            Assert.NotNull(game.TestServiceWithHardware.TestHardware);
            Assert.IsType<TestHardware>(game.TestServiceWithHardware.TestHardware);
            Assert.NotEmpty(typeO.Context.Hardwares);
        }

        [Fact]
        public void AddModule()
        {
            var typeO = TypeO.Create<TestGameWithServiceHardware>(GameName)
                             .LoadModule<TestModule>() as TypeO;
            var module = typeO.Context.Modules.FirstOrDefault(m => m.GetType() == typeof(TestModule)) as TestModule;
            Assert.NotNull(module);
            Assert.IsType<TestModule>(module);
            Assert.NotEmpty(typeO.Context.Modules);
            Assert.Null(module.TestService);
            Assert.Null(module.TestHardware);

            typeO
                .AddHardware<ITestHardware, TestHardware>()
                .AddService<TestServiceWithHardware>();

            typeO.Start();

            Assert.NotNull(module.TestService);
            Assert.NotNull(module.TestHardware);

            typeO = TypeO.Create<TestGameWithServiceHardware>(GameName) as TypeO;
            Assert.Throws<InvalidOperationException>(() => typeO.Start());

            typeO = TypeO.Create<TestGameWithServiceHardware>(GameName) as TypeO;
            typeO.LoadModule<TestRefModule>();
            Assert.Throws<InvalidOperationException>(() => typeO.Start());

            typeO = TypeO.Create<TestGameWithServiceHardware>(GameName) as TypeO;
            typeO.LoadModule<TestRefModule>();
            typeO.LoadModule<TestModule>();
            Assert.Throws<InvalidOperationException>(() => typeO.Start());
        }

        [Fact]
        public void BindContent()
        {
            var typeO = TypeO.Create<TestGame>(GameName)
                .BindContent<BaseContent, SubContent>() as TypeO;
            typeO.Start();

            Assert.NotEmpty(typeO.Context.ContentBinding);
            Assert.NotNull(typeO.Context.ContentBinding[typeof(BaseContent)]);
        }

        [Fact]
        public void LoggerTest()
        {
            var typeO = TypeO.Create<TestGame>(GameName) as TypeO;
            typeO.Start();

            Assert.NotNull(typeO.Context.Logger);
            Assert.IsType<DefaultLogger>(typeO.Context.Logger);

            typeO = TypeO.Create<TestGame>(GameName)
                .SetLogger(LogLevel.None) as TypeO;
            typeO.Start();

            Assert.NotNull(typeO.Context.Logger);
            Assert.IsType<DefaultLogger>(typeO.Context.Logger);
            Assert.Equal(LogLevel.None, (typeO.Context.Logger as DefaultLogger)?.LogLevel);

            typeO = TypeO.Create<TestGame>(GameName)
                .SetLogger<TestLogger>(new DefaultLoggerOption() { LogLevel = LogLevel.None }) as TypeO;
            typeO.Start();

            Assert.NotNull(typeO.Context.Logger);
            Assert.IsType<TestLogger>(typeO.Context.Logger);
            Assert.Equal(LogLevel.None, (typeO.Context.Logger as TestLogger)?.LogLevel);
        }

        [Fact]
        public void DrawThreadCount_DefaultsToAvailableWorkerCount_AndMustBeConfiguredBeforeStart()
        {
            var typeO = TypeO.Create<TestGame>(GameName) as TypeO;

            Assert.InRange(typeO.DrawThreadCount, 1, Math.Max(1, Environment.ProcessorCount - 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => typeO.DrawThreadCount = 0);

            typeO.DrawThreadCount = 2;
            typeO.Start();

            Assert.Throws<InvalidOperationException>(() => typeO.DrawThreadCount = 1);
        }
    }
}
