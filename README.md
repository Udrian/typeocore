# typeocore

## Runtime dependency injection

Mark writable properties on a `TypeOObject` with
`[TypeOEngine.Typedeaf.Core.Attributes.TypeOInject]`. Dependencies are assigned before
`Initialize`, including private properties declared by base classes.
Unmarked properties are never injected.

Supported property types are `Context`, `Game`, `Scene`, `Entity`, `ILogger`, `EntityData`
(including compatible concrete implementations), hardware interfaces, and
registered service types. Game, Scene, EntityData, and Entity properties may use derived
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

## Entity data

In TypeDitor, select **EntityData** in the Create Component dialog to create an
entity data type or derive one from an existing entity data component. Add custom
properties there and implement `InternalInitialize` and `Cleanup` in its generated
source. Entity data components are leaf types and can be added as children of an
entity. Each child creates a separate owned data instance, including when the
entity also has an injected property of the same type. Public child nodes expose
their instances to game code. Data children are initialized during entity
initialization, and their editor property overrides are applied afterward.
They are cleaned up with their entity.

Open **View > Panels > Data** to see placed entity data children in a table. Choose an exact
EntityData type, then edit its properties (except ID and Name) using the same editors and undo history
as the properties panel. Search by entity path, data ID, or value, and select a
namespace to restrict the owning components to that namespace and its children.
Drag a column divider to resize it, or double-click it to fit its contents.
Repeated inherited placements are shown only in their closest component
definition, even when a namespace or search filter is applied. Entity definitions
themselves and live runtime instances are not listed.

Switch the Data panel to **Data templates** to add and edit named templates for the
selected exact EntityData type. In **Edit instances**, select a template in a row,
or right-click an EntityData node and choose **Set EntityData Template**. Linked
fields are read-only and follow template edits; select **No template** or use
**Unlink EntityData Template** to edit the instance independently. Templates are
stored in the project's `TypeO/editor/entity-data-templates.json`; the editor
writes their applied values to component data and generated game code.

Derive data from `EntityData` and mark the owner's writable concrete data
property with `[TypeOInject]`. TypeO creates a separate instance for each owner,
injects its dependencies, and calls its protected `Initialize` before the owner's
initialization. The data type needs a public parameterless constructor.
When an owner is destroyed, `Context.DestroyObject` finds its current concrete
`EntityData` properties and injected interface properties through reflection,
cleans up their data, and unregisters it. Override
the data's `Cleanup` to release its resources. Initialization failures are not
rolled back automatically.

An owned `Logic` can mark a compatible data property with `[TypeOInject]` to
receive the owner's existing instance, including through an interface implemented
by the data class. If the owner has no data, a concrete data property on the
logic creates data owned by that logic instead. A logic that owns its data must
inject `Context` and call `Context.DestroyObject(data)` in its `Cleanup`;
destroying logic never automatically cleans its data, which may be shared.
Multiple matching instances (including data children) or an incompatible owner cause an injection error. TypeO finds the
current data value by reflecting over the owner's data properties, including
private, inherited, and unmarked properties.

## Events

Define an event by deriving from `TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent`.
Every `TypeOObject` has an `Events` endpoint; subscribe and send from `Initialize`
(sending and global subscriptions need the object to be initialized in a context).

```csharp
public class PlayerDied : TypeOEvent { public int Score { get; init; } }

protected override void Initialize()
{
    Events.SubscribeGlobal<PlayerDied>(e => ShowGameOver(e.Score)); // from anywhere in the game
    Events.Subscribe<Hit>(e => Health -= e.Damage);                  // routed to this object
}

Events.EmitGlobal(new PlayerDied { Score = 10 });
Events.Emit(new Hit { Damage = 1 }, EventRoute.Parent | EventRoute.Siblings);
```

Local events travel along `EventRoute` flags in the order `Self`, `Parent` (the
direct `IHasParent.Parent`), `Siblings` (other children of that parent) and
`Descendants` (depth first). Local and global subscriptions are separate: global
subscribers never receive local events and vice versa. Handlers subscribed to a
base event type also receive derived events. Setting `Handled` stops further
delivery, and `Emit`/`EmitGlobal` return whether the event was handled.

`Emit` and `EmitGlobal` call handlers immediately on the calling thread. `Queue`
and `QueueGlobal` defer delivery to the start of the next frame on the update
thread (`Context.Events.DispatchQueued`); events queued while dispatching wait for
the following frame, and queued local events are dropped if their sender is cleaned
up first. Subscriptions return an `IDisposable` and are removed automatically when
the object is cleaned up or destroyed. `Context.Events` can also send and subscribe
to global events without an owning object; dispose those subscriptions yourself.

Built-in events (all in `TypeOEngine.Typedeaf.Core.Engine.Events`):

| Event | Kind | Sent when |
|---|---|---|
| `ChildAddedEvent` | local, to the parent | an object with an `IHasParent.Parent` (entity, drawable, logic, entity data, ...) finished initializing |
| `ChildRemovedEvent` | local, to the parent | such a child was cleaned up or destroyed (after its own cleanup) |
| `SceneChangedEvent` | global | `SceneManager.SetScene` switched scenes, after `OnExit`/`OnEnter` |
| `GameStartedEvent` | global | everything is initialized, right before the game loop starts |
| `GameExitingEvent` | global | the loop stopped, before the game, services, hardware and modules are cleaned up |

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