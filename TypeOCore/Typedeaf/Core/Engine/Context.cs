using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Collections.Concurrent;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Engine.Hardwares;
using TypeOEngine.Typedeaf.Core.Engine.Hardwares.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Graphics;
using TypeOEngine.Typedeaf.Core.Engine.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Services;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Engine
    {
        /// <summary>Holds the runtime state and services for a running TypeO game.</summary>
        public class Context
        {
            /// <summary>Gets the name assigned to this game context.</summary>
            public string Name { get; internal set; }
            /// <summary>Gets the game instance associated with this context.</summary>
            public Game Game { get; internal set; }
            /// <summary>Gets the TypeO runtime that owns this context.</summary>
            public TypeO TypeO { get; internal set; }
            /// <summary>Gets the elapsed time since the game started.</summary>
            public TimeSpan TimeSinceStart { get; internal set; }
            /// <summary>Gets the time at which the game started.</summary>
            public DateTime StartTime { get; internal set; }
            /// <summary>Gets the time of the previous game update.</summary>
            public DateTime LastTick { get; internal set; }
            /// <summary>Gets the modules loaded into this context.</summary>
            public List<Module> Modules { get; internal set; }
            /// <summary>Gets the hardware instances registered by interface type.</summary>
            public Dictionary<Type, Hardware> Hardwares { get; internal set; }
            /// <summary>Gets the registered services, grouped by service type and identifier.</summary>
            public Dictionary<Type, Dictionary<string, Service>> Services { get; internal set; }
            /// <summary>Gets the mappings from content base types to concrete content types.</summary>
            public Dictionary<Type, Type> ContentBinding { get; internal set; }
            private Dictionary<string, TypeOObject> IDToTypeOObjectMap { get; set; }
            private readonly ConcurrentDictionary<Type, (PropertyInfo Property, TypeOInjectAttribute Attribute)[]> InjectionProperties = new();
            private readonly ConcurrentDictionary<Type, PropertyInfo[]> DataProperties = new();
            /// <summary>Gets the logger used by this context.</summary>
            public Logger Logger { get; internal set; }
            /// <summary>Gets the event manager that sends global and local events between this context's objects.</summary>
            public EventManager Events { get; } = new EventManager();
            internal DrawThreadPool DrawWorkers { get; private set; }

            private readonly AutoResetEvent _updateRequested = new(false);
            private readonly AutoResetEvent _updateCompleted = new(false);
            private readonly AutoResetEvent _drawCompleted = new(false);
            private readonly AutoResetEvent _mainThreadUpdateRequested = new(false);
            private readonly AutoResetEvent _mainThreadUpdateCompleted = new(false);
            private readonly SemaphoreSlim _processGameLock = new(1, 1);
            private Thread _updateThread;
            private volatile bool _stopUpdateThread;
            private double _pendingDelta;
            private bool _shouldDrawFrame;
            private ExceptionDispatchInfo _updateException;
            private Action _mainThreadUpdateAction;
            private ExceptionDispatchInfo _mainThreadUpdateException;

            internal Context(Game game, TypeO typeO, string name) : base()
            {
                Name = name;
                Game = game;
                TypeO = typeO;
                LastTick = DateTime.UtcNow;
                Modules = new List<Module>();
                Hardwares = new Dictionary<Type, Hardware>();
                Services = new Dictionary<Type, Dictionary<string, Service>>();
                ContentBinding = new Dictionary<Type, Type>();
                IDToTypeOObjectMap = new Dictionary<string, TypeOObject>();
            }

            internal Entity CreateEntity(Type type, EntityList parentList, bool pushToUpdateLoop = true, bool pushToDrawStack = true, string id = null, DrawStack drawStack = null)
            {
                Logger.Log(LogLevel.Ludacris, $"Creating Entity of type '{type.FullName}' into {parentList.GetType().FullName}");

                var entity = Activator.CreateInstance(type) as Entity;

                return CreateEntity(entity, parentList, id, pushToUpdateLoop, pushToDrawStack, drawStack);
            }

            internal E CreateEntity<E>(EntityList parentList, bool pushToUpdateLoop = true, bool pushToDrawStack = true, string id = null, DrawStack drawStack = null) where E : Entity, new()
            {
                Logger.Log(LogLevel.Ludacris, $"Creating Entity of type '{typeof(E).FullName}' into {parentList.GetType().FullName}");

                var entity = new E();

                return CreateEntity(entity, parentList, id, pushToUpdateLoop, pushToDrawStack, drawStack) as E;
            }

            private Entity CreateEntity(Entity entity, EntityList parentList, string id = null, bool pushToUpdateLoop = true, bool pushToDrawStack = true, DrawStack drawStack = null)
            {
                entity.Parent = drawStack ?? parentList.Parent;
                entity.ParentEntityList = parentList;
                entity.DrawStack = drawStack ?? parentList.Entity?.DrawStack ?? parentList.Scene?.DrawStack;
                entity.UpdateLoop = parentList.Entity?.UpdateLoop ?? parentList.Scene?.UpdateLoop;
                entity.ContentLoader = parentList.Entity?.ContentLoader ?? parentList.Scene?.ContentLoader;
                entity.ID = id;

                InitializeObject(entity, parentList);

                if (pushToUpdateLoop && entity.UpdateLoop != null && entity is IUpdatable updatable)
                {
                    entity.UpdateLoop.Push(updatable);
                }

                if (pushToDrawStack && entity.DrawStack != null && entity is IDrawable drawable)
                {
                    entity.DrawStack.Push(drawable);
                }

                return entity;
            }

            private volatile bool ExitApplication = false;
            /// <summary>Requests that the game loop stop.</summary>
            public void Exit()
            {
                ExitApplication = true;
                if (!_processGameLock.Wait(0))
                    return;

                try
                {
                    _stopUpdateThread = true;
                    _updateRequested.Set();
                    DrawWorkers?.Dispose();
                }
                finally
                {
                    _processGameLock.Release();
                }
            }

            internal void Start()
            {
                StartTime = DateTime.UtcNow;

                foreach (var module in Modules)
                {
                    if (module.WillLoadExtensions)
                    {
                        module.DoLoadExtensions(TypeO);
                    }
                }

                if (Logger == null)
                {
                    TypeO.SetLogger();
                }

                InitializeObject(Logger);
                Logger.Log($"Game started at: {StartTime}");
                Logger.Log($"Logger of type '{Logger.GetType().FullName}' loaded");

                //Initialize Hardware
                foreach (var hardware in Hardwares.Values)
                {
                    InitializeObject(hardware);

                    Logger.Log($"Hardware of type '{hardware.GetType().FullName}' loaded");
                }

                //Create Services
                foreach (var serviceIdPair in Services)
                {
                    foreach (var servicePair in serviceIdPair.Value)
                    {
                        var service = servicePair.Value;
                        InitializeObject(service);

                        Logger.Log($"Service of type '{service.GetType().FullName}' loaded");
                    }
                }

                //Set modules Hardware and initialize
                foreach (var module in Modules)
                {
                    InitializeObject(module);

                    Logger.Log($"Module of type '{module.GetType().FullName}' loaded");
                }

                //Setup content binding
                foreach (var binding in ContentBinding)
                {
                    var bindingTo = binding.Value;
                    var bindingFrom = binding.Key;

                    if (!bindingTo.IsSubclassOf(bindingFrom))
                    {
                        var message = $"Content Binding from '{bindingFrom.Name}' must be of a base type to '{bindingTo.Name}'";
                        Logger.Log(LogLevel.Fatal, message);
                        throw new ArgumentException(message);
                    }
                }

                //Initialize the game
                DrawWorkers = new DrawThreadPool(Name, TypeO.DrawThreadCount);
                try
                {
                    InitializeObject(Game);
                }
                catch
                {
                    DrawWorkers.Dispose();
                    DrawWorkers = null;
                    throw;
                }

                Logger.Log($"Game of type '{Game.GetType().FullName}' loaded");

                Logger.Log($"Everything loaded successfully, spinning up game loop");
                Game.GameStarted.Emit(new GameStartedEvent());
                if (ExitApplication)
                {
                    Cleanup();
                    return;
                }

                try
                {
                    StartUpdateThread();
                }
                catch
                {
                    DrawWorkers.Dispose();
                    DrawWorkers = null;
                    throw;
                }
                if (Game.RunSynchronously)
                {
                    try
                    {
                        while (!ExitApplication)
                        {
                            ProcessGame();
                        }
                    }
                    finally
                    {
                        try
                        {
                            StopUpdateThread();
                        }
                        finally
                        {
                            DrawWorkers?.Dispose();
                            DrawWorkers = null;
                        }
                    }
                    Cleanup();
                    return;
                }

            }

            /// <summary>
            /// Processes one frame, coordinating the update thread with drawing on the calling thread.
            /// </summary>
            /// <remarks>Each frame waits for the single update thread to finish, draws on the calling thread, then
            /// releases the update thread to begin the next frame.</remarks>
            public void ProcessGame()
            {
                if (_updateThread == null)
                    throw new InvalidOperationException("The game runtime must be started before processing frames.");

                _processGameLock.Wait();
                try
                {
                    if (ExitApplication)
                    {
                        _stopUpdateThread = true;
                        _updateRequested.Set();
                        DrawWorkers?.Dispose();
                        return;
                    }

                    if (!_updateThread.IsAlive)
                    {
                        if (ExitApplication)
                            return;
                        throw new InvalidOperationException("The update thread has stopped unexpectedly.");
                    }

                    var now = DateTime.UtcNow;
                    TimeSinceStart = now - StartTime;
                    _pendingDelta = (now - LastTick).TotalSeconds;
                    LastTick = now;
                    _updateException = null;
                    _mainThreadUpdateAction = null;
                    _mainThreadUpdateException = null;

                    _updateRequested.Set();
                    WaitForUpdate();

                    var updateException = _updateException;
                    try
                    {
                        if (updateException == null && _shouldDrawFrame)
                            Game.Draw();
                    }
                    finally
                    {
                        _drawCompleted.Set();
                    }

                    updateException?.Throw();
                }
                finally
                {
                    _processGameLock.Release();
                }
            }

            private void StartUpdateThread()
            {
                if (_updateThread != null)
                    throw new InvalidOperationException("The update thread has already been started.");

                _stopUpdateThread = false;
                _updateThread = new Thread(UpdateThreadLoop)
                {
                    IsBackground = true,
                    Name = $"{Name} Update"
                };
                _updateThread.Start();
            }

            private void StopUpdateThread()
            {
                var updateThread = _updateThread;
                if (updateThread == null)
                    return;
                if (Thread.CurrentThread == updateThread)
                    throw new InvalidOperationException("The update thread cannot stop itself.");

                _processGameLock.Wait();
                try
                {
                    _stopUpdateThread = true;
                    _drawCompleted.Set();
                    _updateRequested.Set();
                    updateThread.Join();
                    _updateThread = null;
                }
                finally
                {
                    _processGameLock.Release();
                }
            }

            private void UpdateThreadLoop()
            {
                using (CanvasDrawCommandQueue.EnterWorkerThread())
                {
                    while (true)
                    {
                        _updateRequested.WaitOne();
                        if (_stopUpdateThread)
                            return;

                        try
                        {
                            _shouldDrawFrame = !ExitApplication && UpdateFrame(_pendingDelta);
                        }
                        catch (Exception exception)
                        {
                            _updateException = ExceptionDispatchInfo.Capture(exception);
                            _shouldDrawFrame = false;
                        }
                        finally
                        {
                            _updateCompleted.Set();
                        }

                        _drawCompleted.WaitOne();
                        if (ExitApplication || _stopUpdateThread)
                        {
                            if (ExitApplication)
                                DrawWorkers?.Dispose();
                            return;
                        }
                    }
                }
            }

            private void WaitForUpdate()
            {
                var waitHandles = new WaitHandle[] { _updateCompleted, _mainThreadUpdateRequested };
                while (WaitHandle.WaitAny(waitHandles) != 0)
                {
                    try
                    {
                        var action = _mainThreadUpdateAction
                            ?? throw new InvalidOperationException("A main-thread update was requested without an action.");
                        action();
                    }
                    catch (Exception exception)
                    {
                        _mainThreadUpdateException = ExceptionDispatchInfo.Capture(exception);
                    }
                    finally
                    {
                        _mainThreadUpdateAction = null;
                        _mainThreadUpdateCompleted.Set();
                    }
                }
            }

            private bool UpdateFrame(double dt)
            {
                Events.DispatchQueued();

                foreach (var module in Modules)
                    UpdateComponent(module as IUpdatable, dt);

                foreach (var hardware in Hardwares.Values)
                    UpdateComponent(hardware as IUpdatable, dt);

                foreach (var services in Services.Values)
                {
                    foreach (var service in services.Values)
                        UpdateComponent(service as IUpdatable, dt);
                }

                if (ExitApplication)
                    return false;

                Game.Update(dt);
                return true;
            }

            private void UpdateComponent(IUpdatable updatable, double dt)
            {
                if (updatable?.Pause != false)
                    return;

                if (updatable is IMainThreadUpdatable)
                {
                    _mainThreadUpdateAction = () => updatable.Update(dt);
                    _mainThreadUpdateRequested.Set();
                    _mainThreadUpdateCompleted.WaitOne();

                    var exception = _mainThreadUpdateException;
                    _mainThreadUpdateException = null;
                    exception?.Throw();
                    return;
                }

                updatable.Update(dt);
            }

            /// <summary>
            /// Performs cleanup operations for the game and its associated resources.
            /// </summary>
            /// <remarks>This method ensures that all game-related resources, including services,
            /// hardware components, and modules, are properly cleaned up. It also logs the cleanup process and
            /// finalizes the logger. Call this method before exiting the game to release resources and avoid potential
            /// memory leaks.</remarks>
            public void Cleanup()
            {
                StopUpdateThread();
                DrawWorkers?.Dispose();
                DrawWorkers = null;
                Logger.Log("Exiting game, initiating cleanup");

                if (Game.Initialized)
                    Game.GameExiting.Emit(new GameExitingEvent());

                //Cleanup
                Game.DoCleanup();

                foreach (var serviceIdPair in Services)
                {
                    foreach (var servicePair in serviceIdPair.Value)
                    {
                        servicePair.Value.DoCleanup();
                    }
                }

                foreach (var hardware in Hardwares)
                {
                    hardware.Value.DoCleanup();
                }

                foreach (var module in Modules)
                {
                    module.DoCleanup();
                }

                Logger.Log("Bye bye\n\r\n\r");
                Logger.DoCleanup();
            }

            /// <summary>Injects context dependencies, registers, and initializes a TypeO object.</summary>
            public void InitializeObject(TypeOObject obj, TypeOObject from = null)
            {
                if (obj.Initialized)
                    throw new InvalidOperationException($"Object '{obj.GetType().FullName}' is already initialized.");

                InjectDependencies(obj, from, dataPhase: false);

                Logger.Log(LogLevel.Debug, $"Initializing obj '{obj.GetType().FullName}'" + (from != null ? $" from '{from.GetType().FullName}'" : ""));

                if (string.IsNullOrEmpty(obj.ID))
                {
                    obj.ID = Guid.NewGuid().ToString();
                }
                IDToTypeOObjectMap.Add((obj is IHasParent parent ? parent.FullParentPath : string.Empty) + obj.ID, obj);
                Events.Attach(obj);

                InjectDependencies(obj, from, dataPhase: true);

                if (obj is IHasEntities hasEntities)
                {
                    hasEntities.Entities = new EntityList
                    {
                        Parent = obj,
                        Scene = obj as Scene ?? (obj as Entity)?.ParentEntityList?.Scene
                    };
                    Logger.Log(LogLevel.Ludacris, $"Creating EntityList in {obj.GetType().FullName}");
                    InitializeObject(hasEntities.Entities, obj);
                }

                Logger.Log(LogLevel.Debug, $"´Calling Initialize on '{obj.GetType().FullName}'" + (from != null ? $" from '{from.GetType().FullName}'" : ""));
                obj.DoInitialize();
                Events.NotifyChildAdded(obj);
            }

            /// <summary>Unregisters an object and cleans up its entity data. Logic-owned data must be destroyed explicitly.</summary>
            public void DestroyObject(TypeOObject obj)
            {
                DestroyObject(obj, new HashSet<TypeOObject>(ReferenceEqualityComparer.Instance));
            }

            private void DestroyObject(TypeOObject obj, HashSet<TypeOObject> visited)
            {
                if (!visited.Add(obj))
                    return;
                var key = (obj is IHasParent parent ? parent.FullParentPath : string.Empty) + obj.ID;
                if (obj is EntityData && obj.Initialized)
                {
                    if (!IDToTypeOObjectMap.TryGetValue(key, out var registeredData) || !ReferenceEquals(registeredData, obj))
                        throw new InvalidOperationException($"Entity data '{obj.GetType().FullName}' is not registered in this context.");
                    obj.DoCleanup();
                }
                if (obj is not Logic)
                {
                    foreach (var property in DataProperties.GetOrAdd(obj.GetType(), FindDataProperties))
                    {
                        if (!typeof(EntityData).IsAssignableFrom(property.PropertyType) &&
                            property.GetCustomAttribute<TypeOInjectAttribute>(inherit: true) == null)
                            continue;
                        if (property.GetMethod == null)
                            throw InjectionError(obj, property, "must have a getter to clean up entity data");
                        if (property.GetValue(obj) is EntityData data)
                            DestroyObject(data, visited);
                    }
                }
                if (obj is Entity entity)
                {
                    foreach (var data in entity.OwnedData.ToArray())
                        DestroyObject(data, visited);
                }
                if (IDToTypeOObjectMap.TryGetValue(key, out var registered) && ReferenceEquals(registered, obj))
                    IDToTypeOObjectMap.Remove(key);
                Events.Detach(obj);
                if (obj is EntityData ownedData && ownedData.Parent is Entity owner)
                    owner.ForgetData(ownedData);
            }

            private void InjectDependencies(TypeOObject obj, TypeOObject from, bool dataPhase)
            {
                foreach (var (property, attribute) in GetInjectionProperties(obj.GetType()))
                {
                    var type = property.PropertyType;
                    if (typeof(EntityData).IsAssignableFrom(type) != dataPhase)
                        continue;
                    if (property.SetMethod == null || property.SetMethod.IsStatic || property.GetIndexParameters().Length != 0)
                        throw InjectionError(obj, property, "must be a writable instance property without index parameters");

                    object value;
                    if (type == typeof(Context))
                        value = this;
                    else if (typeof(Game).IsAssignableFrom(type))
                        value = Game;
                    else if (typeof(Scene).IsAssignableFrom(type))
                        value = Game.Scenes?.GetScene(type);
                    else if (typeof(Entity).IsAssignableFrom(type))
                        value = FindParentEntity(type, from ?? (obj as IHasParent)?.Parent);
                    else if (typeof(ILogger).IsAssignableFrom(type))
                        value = Logger;
                    else if (typeof(IHardware).IsAssignableFrom(type))
                    {
                        Hardwares.TryGetValue(type, out var hardware);
                        value = hardware;
                    }
                    else if (typeof(Service).IsAssignableFrom(type))
                    {
                        value = Services.TryGetValue(type, out var services) &&
                            services.TryGetValue(attribute.Id, out var service) ? service : null;
                    }
                    else if (typeof(EntityData).IsAssignableFrom(type) || obj is Logic)
                    {
                        value = ResolveEntityData(obj, from ?? (obj as IHasParent)?.Parent, property);
                    }
                    else
                        throw InjectionError(obj, property, "has an unsupported dependency type");

                    if (value != null && !type.IsInstanceOfType(value))
                        throw InjectionError(obj, property, $"cannot accept dependency of type '{value.GetType().FullName}'");
                    if (value == null && !attribute.Optional)
                        throw InjectionError(obj, property, $"has no available dependency (service ID '{attribute.Id}')");

                    property.SetValue(obj, value);
                    if (!ReferenceEquals(obj, Logger))
                        Logger.Log(LogLevel.Ludacris, $"Injected '{type.FullName}' into '{property.Name}' on '{obj.GetType().FullName}'");
                }
            }

            private EntityData ResolveEntityData(TypeOObject obj, TypeOObject from, PropertyInfo property)
            {
                var type = property.PropertyType;
                if (obj is Logic && from != null)
                {
                    var ownerData = GetOwnerData(from, type);
                    var matches = ownerData.Where(type.IsInstanceOfType).ToList();
                    if (matches.Count > 1)
                        throw InjectionError(obj, property, "matches more than one owned entity data object");
                    if (matches.Count == 1)
                        return matches[0];
                    if (ownerData.Count > 0 && typeof(EntityData).IsAssignableFrom(type))
                        throw InjectionError(obj, property, "does not match the owner's entity data");
                }

                if (!typeof(EntityData).IsAssignableFrom(type))
                    throw InjectionError(obj, property, "has an unsupported dependency type");
                if (type.IsAbstract || type.IsInterface)
                    return null;
                if (type.GetConstructor(Type.EmptyTypes) == null)
                    throw InjectionError(obj, property, "requires a public parameterless constructor");

                ValidateDataDependencies(obj, property, new HashSet<Type>());
                var data = (EntityData)Activator.CreateInstance(type);
                InitializeObject(data, obj);
                return data;
            }

            private void ValidateDataDependencies(TypeOObject obj, PropertyInfo property, HashSet<Type> path)
            {
                var type = property.PropertyType;
                if (!path.Add(type))
                    throw InjectionError(obj, property, "would create a circular entity data dependency");
                foreach (var (dependency, _) in GetInjectionProperties(type))
                {
                    var dependencyType = dependency.PropertyType;
                    if (typeof(EntityData).IsAssignableFrom(dependencyType) && !dependencyType.IsAbstract)
                        ValidateDataDependencies(obj, dependency, path);
                }
                path.Remove(type);
            }

            private List<EntityData> GetOwnerData(TypeOObject owner, Type requestedType)
            {
                var result = new List<EntityData>();
                if (owner is Entity entity)
                    result.AddRange(entity.OwnedData);
                foreach (var property in DataProperties.GetOrAdd(owner.GetType(), FindDataProperties))
                {
                    var declaredType = property.PropertyType;
                    if (requestedType.IsInterface && declaredType.IsSealed && !requestedType.IsAssignableFrom(declaredType))
                        continue;
                    if (!typeof(EntityData).IsAssignableFrom(declaredType) &&
                        !requestedType.IsAssignableFrom(declaredType) &&
                        !declaredType.IsAssignableFrom(requestedType))
                        continue;
                    if (property.GetMethod == null)
                        throw InjectionError(owner, property, "must have a getter to share entity data");
                    if (property.GetValue(owner) is EntityData data && !result.Any(existing => ReferenceEquals(existing, data)))
                        result.Add(data);
                }
                return result;
            }

            private static PropertyInfo[] FindDataProperties(Type type)
            {
                var result = new List<PropertyInfo>();
                var overridden = new HashSet<MethodInfo>();
                for (var current = type; current != null; current = current.BaseType)
                {
                    foreach (var property in current.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        var accessor = property.GetMethod ?? property.SetMethod;
                        if (accessor == null || !overridden.Add(accessor.GetBaseDefinition()) || property.GetIndexParameters().Length != 0)
                            continue;
                        if (typeof(EntityData).IsAssignableFrom(property.PropertyType) || property.PropertyType.IsInterface)
                            result.Add(property);
                    }
                }
                return result.ToArray();
            }

            private static Entity FindParentEntity(Type type, TypeOObject from)
            {
                for (var current = from; current != null; current = (current as IHasParent)?.Parent)
                {
                    if (current is Entity entity && type.IsInstanceOfType(entity))
                        return entity;
                }
                return null;
            }

            private InvalidOperationException InjectionError(TypeOObject obj, PropertyInfo property, string reason)
            {
                var message = $"Injection property '{property.Name}' of type '{property.PropertyType.FullName}' on '{obj.GetType().FullName}' {reason}.";
                if (!ReferenceEquals(obj, Logger))
                    Logger.Log(LogLevel.Error, message);
                return new InvalidOperationException(message);
            }

            private (PropertyInfo Property, TypeOInjectAttribute Attribute)[] GetInjectionProperties(Type type)
            {
                return InjectionProperties.GetOrAdd(type, static objectType =>
                {
                    var result = new List<(PropertyInfo, TypeOInjectAttribute)>();
                    var overridden = new HashSet<MethodInfo>();
                    for (var current = objectType; current != null; current = current.BaseType)
                    {
                        foreach (var property in current.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                        {
                            var accessor = property.GetMethod ?? property.SetMethod;
                            if (accessor != null && !overridden.Add(accessor.GetBaseDefinition()))
                                continue;
                            var attribute = property.GetCustomAttribute<TypeOInjectAttribute>(inherit: true);
                            if (attribute != null)
                                result.Add((property, attribute));
                        }
                    }
                    return result.ToArray();
                });
            }

            internal Drawable CreateDrawable(Type type, TypeOObject obj, DrawStack drawStack, DrawableOption<Drawable> option, string id = null)
            {
                Logger.Log(LogLevel.Ludacris, $"Creating Drawable of type '{type.FullName}' into {obj.GetType().FullName}");

                var drawable = Activator.CreateInstance(type) as Drawable;
                drawable.Parent = obj;
                drawable.ContentLoader = Game.ContentLoader;
                drawable.ID = id;

                InitializeObject(drawable, obj);
                option?.Create(drawable);

                if (drawStack != null)
                {
                    drawable.DrawStack = drawStack;
                    drawStack.Push(drawable);
                }

                return drawable;
            }

            internal D CreateDrawable<D>(TypeOObject obj, DrawStack drawStack, DrawableOption<D> option, string id = null) where D : Drawable, new()
            {
                Logger.Log(LogLevel.Ludacris, $"Creating Drawable of type '{typeof(D).FullName}' into {obj.GetType().FullName}");

                var drawable = new D()
                {
                    ID = id,
                    Parent = obj,
                    ContentLoader = Game.ContentLoader
                };

                InitializeObject(drawable, obj);
                option?.Create(drawable);

                if (drawStack != null)
                {
                    drawable.DrawStack = drawStack;
                    drawStack.Push(drawable);
                }

                return drawable;
            }

            internal void DestroyDrawable(Drawable drawable, DrawStack drawStack)
            {
                if (drawStack != null)
                {
                    drawStack.Pop(drawable);
                }
                drawable.DoCleanup();
                DestroyObject(drawable);
            }

            internal L CreateLogic<L>(TypeOObject obj, UpdateLoop updateLoop, LogicOption<L> option, string id = null) where L : Logic, new()
            {
                Logger.Log(LogLevel.Ludacris, $"Creating Logic of type '{typeof(L).FullName}' into {obj.GetType().FullName}");

                return (L)CreateLogic(new L(), obj, updateLoop, id, logic => option?.Create((L)logic));
            }

            internal Logic CreateLogic(Type type, TypeOObject obj, UpdateLoop updateLoop, string id = null)
            {
                ArgumentNullException.ThrowIfNull(type);
                if (!typeof(Logic).IsAssignableFrom(type) || type.IsAbstract)
                    throw new ArgumentException("The type must be a concrete Logic type.", nameof(type));
                Logger.Log(LogLevel.Ludacris, $"Creating Logic of type '{type.FullName}' into {obj.GetType().FullName}");
                return CreateLogic((Logic)Activator.CreateInstance(type), obj, updateLoop, id);
            }

            private Logic CreateLogic(Logic logic, TypeOObject obj, UpdateLoop updateLoop, string id, Action<Logic> configure = null)
            {
                logic.Parent = obj;
                logic.ID = id;
                InitializeObject(logic, obj);
                configure?.Invoke(logic);
                updateLoop?.Push(logic);
                return logic;
            }

            internal void DestroyLogic(Logic logic, UpdateLoop updateLoop)
            {
                if (updateLoop != null)
                {
                    updateLoop.Pop(logic);
                }
                logic.DoCleanup();
                DestroyObject(logic);
            }

            /// <summary>Registers a new service instance under the specified identifier.</summary>
            public void AddService<S>(string id = "") where S : Service, new()
            {
                //Instantiate the Service
                var service = new S();
                var ServiceType = typeof(S);

                if (!Services.ContainsKey(ServiceType))
                {
                    Services.Add(ServiceType, new Dictionary<string, Service>());
                }

                if (Services[ServiceType].ContainsKey(id))
                {
                    var message = $"Service of type '{ServiceType.Name}' already have key Id '{id}'";
                    Logger.Log(LogLevel.Fatal, message);
                    throw new ArgumentException(message);
                }

                Services[ServiceType].Add(id, service);
            }

            /// <summary>Gets a registered service by type and identifier, or <see langword="null"/> if none is registered.</summary>
            public S GetService<S>(string id = "") where S : Service, new()
            {
                var ServiceType = typeof(S);
                if (!Services.ContainsKey(ServiceType))
                {
                    Logger.Log(LogLevel.Warning, $"Service of type '{ServiceType.Name}' does not exist");
                    return null;
                }
                if (!Services[ServiceType].ContainsKey(id))
                {
                    Logger.Log(LogLevel.Warning, $"Service of type '{ServiceType.Name}' does not exist with id '{id}'");
                    return null;
                }

                return Services[ServiceType][id] as S;
            }

            /// <summary>Gets a registered object by identifier if it is of the requested type.</summary>
            public O GetTypeOObjectByID<O>(string id) where O : TypeOObject
            {
                if (!IDToTypeOObjectMap.ContainsKey(id))
                {
                    Logger.Log(LogLevel.Warning, $"TypeOObject with id '{id}' does not exist");
                    return null;
                }

                var typeOObject = IDToTypeOObjectMap[id] as O;
                if (typeOObject == null)
                    Logger.Log(LogLevel.Warning, $"TypeOObject with id '{id}' is not of type '{typeof(O).FullName}'");
                return typeOObject;
            }

            /// <summary>Returns the objects currently registered with this context.</summary>
            public List<TypeOObject> ListAllTypeOObjects()
            {
                return IDToTypeOObjectMap.Values.ToList();
            }
        }
    }
}
