# typeocore

## Runtime dependency injection

Mark writable properties on a `TypeOObject` with
`[TypeOEngine.Typedeaf.Core.Attributes.TypeOInject]`. Dependencies are assigned before
`Initialize`, including private properties declared by base classes.
Unmarked properties are never injected.

Supported property types are `Context`, `Game`, `Scene`, `Entity`, `ILogger`
(including compatible concrete implementations), hardware interfaces, and
registered service types. Game, Scene, and Entity properties may use derived
types. Scene resolves through `Game.Scenes.GetScene` using the property type:
an exact registered type wins, followed by a single assignable scene. If multiple
scenes match, the compatible `CurrentScene` is used; otherwise no scene is selected.
Entity resolution walks from the initialization source (or the object's parent
when no source is supplied) through `IHasParent.Parent`, returning the nearest
entity assignable to the property's type. Context is injected directly into an
attributed property; no context interface is required.

Use `[TypeOInject("primary")]` to select a named service (the default ID is `""`).
Unavailable dependencies and incompatible types throw descriptive
`InvalidOperationException`s. `[TypeOInject(Optional = true)]` permits a missing
dependency to be null; internal entity lists use this for their Entity link.
Their owning Scene is assigned structurally when the list is created, so inactive
scenes keep their own entity draw/update stacks regardless of the current scene.
Unsupported types, read-only properties, static properties, and indexers
are configuration errors even when optional.

## Scene lifecycle

`SceneManager.GetScene<S>()` (or `GetScene(Type)`) only looks up existing scenes,
using the same type selection as injection. It returns null when none can be
selected and never creates, initializes, or activates a scene.

`SceneManager.CreateScene` creates and initializes a scene immediately, without
activating it. Repeated calls return the existing initialized scene. Properties
assigned after creation therefore override the scene's initialization defaults.
Scene initialization runs before those assignments; use `OnEnter` for work that
needs the final values.
`SetScene` creates a missing scene, then switches to it and calls `OnExit` and
`OnEnter`; it does not reinitialize an existing scene. During initialization,
`CurrentScene` still refers to the previously active scene (or is null).

Implement `InternalUpdate` in a generated scene to run custom logic after its
entities and update loop. Derived scenes can call `base.InternalUpdate()` to
retain their parent scene's logic. Setting `Pause` to `true` skips scene updates
through `SceneManager` without stopping drawing.

Implement `InternalDraw` in a generated scene to draw custom content after its
draw stacks and before the canvas is presented. Derived scenes can call
`base.InternalDraw()` to retain their parent scene's drawing. Existing root
scene source files without this hook need `protected virtual void InternalDraw() { }`
added manually. Setting `Hide` to `true` skips scene drawing through
`SceneManager` without stopping updates.