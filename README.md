# typeocore

## Content previews

Font content displays sample letters, a pangram, and digits rendered with the
content file's own font, without installing it. Font tooltips fit the entire sample
within the available width above the file metadata, without cropping. Texture previews fit within
400 by 300 pixels without upscaling; tooltips retain original image dimensions
and DPI. Both types use TypeD's persistent thumbnail cache, invalidated by file
contents or generator changes, and shared by the Content panel and content picker.

## Editor timeline

With Basic2d enabled, create an entity type based on **AnimationEntity** (which
inherits **Entity2d**) and add children, such as drawables, entities, logic, or
entity data. Open **View > Panels > Timeline** and focus the animation or a child.
Add as many layers as needed. Select a layer and use **+** beside **Layer children** to choose an
available child. Right-click a layer child for **Add to layer**, **Remove from
layer**, or **Select Properties**. A layer may contain multiple children, and a
child may appear in multiple layers. Newly added children initially have all eligible
properties selected. An asterisk marks a customized selection; hover over the child
to see its selected properties.
The layer list, timeline, and children/properties sections scroll independently;
timeline tracks retain their layer names when the sections are scrolled apart.
Use **+** beside **Layers** to add a layer, and drag a layer's grip to reorder it.
Right-click a layer to add or remove a layer, **Disable/Enable** its animation
contribution, or open **Animation blending...**. Disabled layers keep their
children and keyframes but do not contribute poses or visibility. An animation
child is drawn only when it belongs to at least one enabled layer; unassigned
children and descendants of hidden animation branches are not drawn or picked
in the viewer. This does not overwrite the child's **Hidden** property, which
can still hide a child in an enabled layer.
Disabled and blended layers display indicators in the layer list.
Selecting a layer does not change visibility. Choose **Set active** above the
layer list, or right-click a layer and choose **Set active layer**, to enable
exactly that layer and disable all others as one undoable edit. With Basic2d,
right-click an **AnimationEntity** in the Component Explorer and choose
**Set active layer > layer name** to make the same saved change on that instance.

Set properties in the Properties panel, place the playhead, and use **Add
keyframe** to record the selected properties of every child in the layer. Adding
at an existing frame updates that pose. Scrubbing previews recorded values in the viewer and Properties panel
without changing the designer's base property values. Editing a property changes
its base value; record again to update a pose. Closing the Timeline restores the
base values in the Properties panel. Before a property's first keyframe, its base
value is used. Record **Hidden** to change drawable visibility.
Click a diamond to select it, drag it to move it (snapped to whole frames), or use
its context menu to remove it. A marker cannot move onto another marker in the same layer.
Right-click the timeline to **Add keyframe** at the clicked frame. A track's menu
also includes the layer options; a keyframe's menu includes **Remove keyframe**,
**Interpolate**, and **Lock/Unlock keyframe**. Locked markers have a black center
dot and cannot be individually moved or deleted. Recording over an existing
marker retains its lock; removing its entire layer is still allowed.
With the timeline focused, **Delete** removes the selected unlocked marker,
**Left/Right** steps the playhead one frame, and **Shift+Left/Right** moves the
selected unlocked marker one frame (or steps the playhead when no marker is selected).
With an **AnimationEntity** or one of its children selected, editor commands provide
**Ctrl+Space** to add a keyframe to the selected layer and **Ctrl+Left/Right** to step
backward/forward one frame. The Timeline must be open, but does not need focus:
the shortcuts also work while positioning children in the viewer. These shortcuts
can be reassigned in the editor's shortcut settings. They do not intercept text
editing in input fields; adding a keyframe participates in saving and undo/redo.
Texture children supplied by Basic2d also offer **Generate tile animation...** in
their layer-child menu, with a live preview and one undoable keyframe import.
Drag the ruler or an empty track area to scrub. Enable **Interpolate** on a pose
to interpolate toward the next pose. Numbers, vectors, colors, and equal-length
polygon point lists interpolate; strings, booleans, enums, and content references
hold until the next pose. Different point counts also hold. A teal connector
between diamonds marks an interpolated span; no connector means the pose holds.
The final keyframe has no outgoing span.

Use **Add event** on the selected layer to place a named event at the playhead.
Events appear as output ports in the Graph panel and can trigger inputs such as
Sound's **Play**. Event markers can be selected, dragged, or deleted like
keyframes; multiple markers may use the same name. Disabled layers do not emit
their events. Events on an instance of a built-in animation type belong to that
instance, while events on an editable animation type are declared on that type.
The **Preview events** toggle controls emission during timeline playback;
scrubbing does not emit events. Build and reload the project after changing
graph connections so the viewer uses the updated generated connections.

Layer order determines how overlapping properties are combined, not drawable
stacking. Later enabled layers override earlier layers by default. In the
**Animation blending...** dialog, enable **Blend overlapping values** and set a
weight on a later layer to blend its overlapping
values with the composed earlier layers. Discrete values switch to the later
layer at 50%; properties without an overlap are applied directly. Drawable
**DrawOrder** can be selected and keyframed like other editable properties.
Existing single-child clips are migrated when loaded; their old layer-driven
draw order and automatic pre-keyframe hiding are no longer applied.

The **Animation Control** toolbar group contains the **Start**, **Previous**, **Next**,
and **Play / Pause** icons, plus **Loop** and **Preview events**. **Play / Pause** stays at the right.
The **Animation Timeline** group contains **Interpolate**, **Add keyframe**, and **Add event**.
Both groups default to the top of the Timeline panel and can be moved using the
standard toolbar layout controls. Remove keyframes through their context menu or **Delete**.
The compact, right-aligned status bar contains editable **Frame**, **End**, and **FPS**
fields without up/down spinner buttons, plus **Zoom**, total frame count, and
total duration in seconds. Frame zero counts toward the total:
an End value of 29 means 30 frames, lasting 2.5 seconds at 12 FPS.
Frame numbering starts at zero; **End** is the inclusive last frame and cannot be
reduced past an existing marker. **FPS** controls playback speed, and **Zoom**
controls horizontal scale; scroll horizontally to reach later frames.
Animation data is stored in the component's **Clip** property, participates in
project saving and undo/redo, and is emitted into the generated game code. Timeline
playback controls the viewer independently of runtime autoplay. Closing the Timeline
pauses its transport and releases viewer time control. Without a focused animation,
the panel still supports the original session-only marker UI.

At runtime, `AnimationEntity` uses the normal entity child managers.
Drawables render through the scene's draw stack and inherit the animation entity's
position, scale, rotation, and origin through normal Entity2d transforms. Timeline
layers update their selected, recorded properties and gate child visibility;
other properties retain their normal behavior. **AutoPlay** defaults to true;
use `Play()`, `Stop()`, `Seek(frame)`, and `Pause` to control playback.
For hand-written setup, assign a validated `AnimationClip`, create children with
matching layer target IDs, and call `PrepareAnimation()` after setup. Generated
components do this automatically, including after placed-instance overrides and
children are initialized. Clip changes and preparation must run on the
initialization/render thread so texture and font poses can preload content safely.
Module-defined pose values may implement `IAnimationInterpolatable`.
`AnimationEntity` is registered by TypeDBasic2d; the Timeline remains in TypeDCore
and communicates with animation entities through `IAnimationPlayer`.

## Logic components

Select Logic when creating a component type in TypeDitor. Logic components derive
from `TypeOEngine.Typedeaf.Core.Logic` and can be children of Entities, Scenes or the Game
(including derived types). A Logic can contain service references and logic states.
Implement `Update(double dt)`, `InternalInitialize()` and `Cleanup()` in the
editable source file. Derived logic types call their base lifecycle methods.
Designer-managed initialization applies properties in the generated partial file.

Child logic is created through the parent's `Logics` manager and the context's
`CreateLogic` path, with stable component IDs. Public logic children are exposed
as generated properties, and inherited logic children support property overrides
and removal. `Pause` skips updates without removing the logic.

Add a **LogicStateDefinition** child to a Logic and set its name and
**InitiallyActive** property. Multiple states can be active independently. The
states are authored on the Logic definition, not added, removed or overridden
on its instances inside another component. The
Logic's editable source receives enter, update and exit methods for each state;
their names use the state's name, with numeric suffixes for duplicates.
The existing Logic `Update` runs first, followed by each active state's update.
Pausing the Logic skips both. Initially active states enter after initialization,
and active states exit when the Logic is destroyed.
The Logic's **OnUpdated** graph output fires after each Logic update and its
active-state updates. It does not fire
on frames where the Logic was already paused.

In the Logic's Graph, wire events (including existing event repeaters) to a
state's **Activate**, **Deactivate**, or **Toggle** input.
Logic nodes also expose **ActivateStates**, **DeactivateStates**, and
**ToggleStates**, accepting a `LogicStatesEvent` payload. Connect any trigger,
open its payload diamond, and select state children in **States** using the
searchable picker. Add with **+** or Enter and remove with **X**, just as for
animation layers. All state children are offered, including non-public states;
removed states are excluded. The picker displays names but saves stable child
IDs, so renaming a state keeps existing selections valid. Duplicate names are
disambiguated with their IDs.
An empty selection does nothing, and unselected states remain unchanged.
Duplicate selected IDs are processed once; unknown or empty IDs reject the
selection before any transition is applied.
Previously wired state-transition connections remain supported.
The same transitions are available in code through `ActivateState`,
`DeactivateState`, and `ToggleState`, using the state's ID.
Bulk operations are available through `ActivateStates`, `DeactivateStates`,
and `ToggleStates` with `new LogicStatesEvent { States = new() { stateId } }`.

In any supported component Graph (Entity, Scene, Logic, Drawable or EntityData),
use **Add condition repeater** to create and name a condition node.
Implement the generated `bool` method in that component's editable
source; the node's name field tooltip identifies the method. Its **BecameTrue**
output can connect to a state input or another event input. The method is
evaluated only when an event reaches **Trigger**. Every true evaluation emits
an output, including consecutive true evaluations; false evaluations emit nothing.
There is no automatic per-frame evaluation. To check a Logic condition every
update, explicitly connect **OnUpdated** to **Trigger**. Explicit triggers also
work while the owning component is paused.
Renaming or removing a node does not delete its method implementation.
State and condition methods use readable names (for example `State_Walk_Enter`
and `Condition_CanWalk`). Duplicate names receive suffixes starting at 2.
Renaming updates the methods and references in the component's editable source while
preserving their bodies. Generated method tracking comments should be retained.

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
entity. An entity can have at most one data child of each exact type; a base type
and a derived type count separately. Use `entity.GetData<MyData>()` to get that
child, or null when it does not exist. Public child nodes expose their instances
to game code. Data children are initialized before the other children generated
in the same component, and their editor property overrides are applied afterward.
They are cleaned up with their entity. Base component initialization runs first,
so a base component's logic cannot depend on data added only by a derived component
or to an already-created entity instance.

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

An owned `Logic` can mark a concrete `EntityData` property with `[TypeOInject]`
to receive its entity parent's data child of that exact type. A missing child
causes an injection error unless the property is optional; interface-typed
data injection is not supported. Data created through an injected property on
the owner is separate from its data children and is not returned by `GetData`.
Destroying logic does not destroy its parent's data.

## Events

### Editor event graph

Invalid or duplicate node identifiers are shown as validation errors instead of
preventing the component from opening. Graph editing stays disabled until the
identifiers are repaired.

Open **View > Panels > Graph**, then open or focus an Entity, Scene,
Logic, Drawable, or EntityData component. The graph shows the component, its direct
children, and accessible descendants of child instances.

- Node titles show the component icon and name first, with its type and ID
  path afterward. Each node lists its public, inherited `EventSignal<T>`
  properties marked with `[TypeOEvent]` and graph-authored emitters, even without connections. Ports show the
  property name and payload type; tooltips show the global or local scope.
  Build the game after adding or changing signal properties by hand so the editor can
  discover them; graph-authored ports are available before a class is built,
  alongside its loaded base class's signals. Each node's visibility button uses a list icon for all events
  and a filter icon for connected events only. Its tooltip describes the current
  mode and what clicking will do. This per-node setting is saved with the
  layout and supports undo/redo; hiding ports never removes connections.
- Drag an event output to a node's **New Handle** input to create a generated
  handler. Each connection gets its own handler row; right-click that row to
  disconnect it. The same output can create multiple handlers on a node.
- Attributed input handlers appear on the left of component nodes, alongside
  outputs on the right. Drag an output to a named input to invoke that target's
  method. Parameterless inputs accept any payload; typed inputs accept their
  payload type and derived types. Inputs with configurable payload properties
  also accept unrelated trigger events, constructing their own payload.
  Right-click an input to disconnect its incoming connections. Connected-only
  mode filters both inputs and outputs.
- Mark editable properties of an input's `TypeOEvent` payload with
  `[TypeOProperty]`. Use a concrete, public payload class with a public
  parameterless constructor and public writable properties. Their property
  definitions must be registered, just as for component properties.
  Each incoming connection gets a diamond payload connector on the left of the
  target node, on its own connection line. Click it to open the grouped property
  popup, edit the payload values directly, and press **Apply**.
  String lists default to one item per line unless a module supplies selectable
  options. **Cancel** discards the draft, and
  **Reset to defaults** restores the payload's constructor defaults before applying.
  Configured connectors turn gold. Payload values are saved per connection and
  support undo/redo; read-only and inherited connections can be inspected but
  not edited. Each trigger creates a fresh input payload from its constructor
  defaults and applies the graph's saved values, even when the triggering event
  has the same payload type. The original event is never modified, and its sender
  and local/global scope are preserved. Connections without saved values use
  the payload defaults; inputs without configurable properties still forward
  their incoming events.
  For example, connect **Global > GameStarted** to an AnimationEntity's **Play**,
  open its payload connector, and set **Layers**, **StartFrame**, and **Loop**.
  Modules can customize payload fields through `EventGraphPayloadPropertyHook`,
  including `Property.DynamicOptions` for a searchable string-list picker scoped
  to the receiving component.
  Keyboard and mouse input payloads also expose editable **Key** and **Button**
  enum fields when used as Graph input payloads. Runtime notification references
  such as `ChildAddedEvent.Parent/Child`, `ChildRemovedEvent.Parent/Child`, and
  `SceneChangedEvent.From/To` remain read-only and are forwarded unchanged.
- Right-click a component node and choose **Add event handler...** or
  **Add event emitter...**. Select any available `TypeOEvent` payload type and
  enter a unique C# member name. On child nodes this edits the reusable component
  definition, not just the current instance; built-in and read-only definitions
  cannot be edited. The ports appear immediately without rebuilding the game.
  Undo and redo are supported.
- A named handler generates a public `[TypeOEventHandler]` method in the
  designer-managed `.TypeD.cs` file and a `Handle_<Name>(e)` partial-method body
  in the component's user `.cs` file. Implement the response there and wire
  outputs to its named input. An emitter generates a public `[TypeOEvent]`
  `EventSignal<T>` property in `.TypeD.cs`; emit it from user code with
  `<Name>.Emit(e)` or queue it with `<Name>.Queue(e)`. Handler implementations
  are preserved when an addition is undone.
- `IDrawable` exposes **Hide** and **Show**, which change `Hidden`. `IUpdatable`
  exposes **Pause** and **Unpause**, which change `Pause`. These inputs do not
  prevent queued events from resuming a paused target.
- The **Global** node is always included, even without saved layout or
  connections, and cannot be deleted. It lists exposed global signals and can
  be moved and resized like other nodes.
- Title bars are blue for the opened component, green for children, and purple
  for the global node.
- Right-click a component's title bar for the same context menu as in the
  Component Explorer, including actions contributed by editor modules.
- Drag node headers to arrange the graph, and their bottom-right handles to
  resize them. Sizes are saved with the layout and support undo/redo. Nodes cannot
  shrink below the size needed to keep their visible ports displayed; connections
  follow the node's right edge when its width changes. Right-click a port to disconnect
  its events. Edits and positions support
  undo/redo.
- Use **+ Group** to add a group box. Its **...** button edits the name and
  background color or deletes the group without deleting its nodes. Drag a node
  completely inside a group to attach it; drag it partly or completely out to
  detach it. When groups overlap, the most recently created group that fully
  contains the node receives it. Moving a group moves its attached nodes;
  resizing it leaves them in place and cannot shrink past their bounds. Group
  layout and membership are saved and support undo/redo. Use the arrow in the
  group header to collapse or expand it. Collapsed groups hide their nodes and
  internal connections; connections to other nodes remain visible on the group.
  Moving a collapsed group also moves its hidden nodes.
- Use the mouse wheel to zoom around the pointer and hold the middle mouse button
  to pan, just like the viewer. The graph has no canvas edges: navigation and node
  placement extend in every direction, including negative coordinates.
- The canvas has a dark blue-gray background with minor and major grid lines that
  follow zoom and pan. Grid spacing coarsens when zooming out to stay readable.
- Context menus open
  at the click position and resize to their items, including on repeated openings.
- Drag a component definition from the Component Browser onto a graph node to add
  it as that node's child, or onto the background to add it to the opened component.
  Drops use the normal add-child command, child filters, and undo/redo.
- Adding a child with visible children creates a group containing the child and
  its exposed descendants, initially arranged like the child's own graph. The
  group starts locked; unlock it to edit its layout independently. The child's own connections
  are shown as dashed, read-only lines; new connections belong to the opened
  component, and disconnecting a port only removes its connections.
- Connections to inaccessible descendants end at an anonymous **Hidden**
  marker beside their nearest visible ancestor. Drag a marker to reposition it;
  its saved position moves with that ancestor and supports undo/redo. A marker
  cannot be moved while its ancestor's group is locked. Inherited connections
  remain dashed and read-only.
  When the ancestor's group is collapsed, its external connections attach to
  the group instead.

Connections store the signal property name, payload type, and named target input in the component
JSON's `EventGraph`, alongside the layout. Legacy type-only connections are
migrated when exactly one exposed signal matches; ambiguous or missing matches
remain visible as validation errors and must be disconnected and rewired.
Pass-through, AND, and OR repeater inputs accept different event types, including
multiple connections to one input. Use the repeater header's output button, or
right-click its header and choose **Output event**, to forward a selected input
or emit a new `TypeOEvent`.
AND forwards the latest selected-input event from the current frame when both
inputs have fired. OR fires once on the first input in a frame; if that was not
the selected input, it emits a new `TypeOEvent`. Its selected-input output is
therefore typed as `TypeOEvent`. A selected pass-through or AND input uses its
specific event type when all connections to that input have the same type;
otherwise its output is `TypeOEvent`. Existing repeaters default to forwarding
the triggering event. Disconnect outgoing connections before an edit that would
change the output type.
Subscriptions
are generated in the opened component's initialization, after its children exist.
Endpoints are resolved once through the normal object managers and captured as
direct references; event delivery does not search the component tree.
Named input connections call the target's existing method without generating
partial handler stubs. For generated-handler connections, empty partial handler implementations are added once to its user `.cs` file when
code is saved; put your response there. A handler targeting a descendant receives
that instance as `target`, followed by the event as `e`. Disconnecting a handler
keeps its implementation and declaration, without subscribing it, so user code is
never deleted and undo does not break compilation.

A regular node's ports subscribe directly to its exposed signals. Local signals
notify only their own subscribers; they never propagate to parents, siblings,
or children, even if those objects expose identically named signals.
Global signals are shared by name and compatible payload type throughout the
game. Use explicit graph connections or direct subscriptions to communicate
with other objects.
Child-added/removed signals are exposed only by
child-owning `IHasEntities` components (Scene and Entity), not by every TypeOObject.
They belong on the parent's endpoint. Initial child creation occurs before graph
subscriptions are installed,
so those initial notifications are not replayed. Subscriptions are removed when
the graph owner or source is cleaned up. Missing nodes/types remain visible as
validation errors; remove or repair their connections before regenerating code.

### Runtime API

Expose custom inputs with `TypeOEventHandlerAttribute` on public instance `void`
methods. Use no parameters, or one parameter derived from `TypeOEvent`. An
optional attribute name overrides the method name; input names must be unique.
Inherited methods and attributed interface implementations are discovered too.
Build the game after adding or changing custom input methods. Defaults declared
by the component's interfaces are available before its class is built.

```csharp
[TypeOEventHandler]
public void HideWhenTriggered() => Hidden = true;

[TypeOEventHandler("ReactToDeath")]
public void PlayerDied(PlayerDiedEvent e) => Console.WriteLine(e.Score);
```

Graph connections invoke these inputs automatically. Code can also invoke a bound
input with `target.Events.HandleInput("ReactToDeath", payload)` after initialization.
Handler exceptions propagate normally; they are not swallowed or wrapped in
reflection exceptions.

Define a payload by deriving from
`TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent`, then expose a signal property
with `TypeOEngine.Typedeaf.Core.Attributes.TypeOEventAttribute`. The engine binds
public attributed `EventSignal<T>` properties before `Initialize`, including
inherited properties with private setters. A get-only property can instead be
initialized with `= new();`. Unmarked or non-public properties are not exposed
or automatically bound. Subscribe and emit from `Initialize` or later, not the
constructor.

```csharp
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Events;

public class PlayerDiedEvent : TypeOEvent { public int Score { get; init; } }
public class HitEvent : TypeOEvent { public int Damage { get; init; } }

public class Player : TypeOEngine.Typedeaf.Core.Entities.Entity
{
    [TypeOEvent(Global = true)]
    public EventSignal<PlayerDiedEvent> PlayerDied { get; private set; }

    [TypeOEvent]
    public EventSignal<HitEvent> Hit { get; private set; }

    public int Health { get; private set; } = 10;

    protected override void Initialize()
    {
        base.Initialize();
        Hit.Subscribe(e => Health -= e.Damage);
    }

    public void TakeHit(int damage) => Hit.Emit(new HitEvent { Damage = damage });
    public void Die(int score) => PlayerDied.Queue(new PlayerDiedEvent { Score = score });
}
```

`signal.Subscribe(handler)` returns an `IDisposable`; dispose it or call
`signal.Unsubscribe(handler)` to remove that handler. Local signal subscribers
observe only that signal's emissions. Different objects and property names
remain independent even if their payload types are identical. Global signals
notify subscribers to that named global signal anywhere
in the game. Local and global subscriptions are separate. Base-payload
subscribers also receive derived payloads. Setting `Handled` stops further
delivery; `signal.Emit` returns whether the event was handled.

`signal.Emit` calls handlers immediately on the calling thread. `signal.Queue`
defers delivery to the start of the next frame on the update thread
(`Context.Events.DispatchQueued`); emissions queued while dispatching wait for
the following frame, and queued signals are dropped if their owner is cleaned up
first. Subscriptions are removed automatically on cleanup or destruction.
`Events.SubscribeTo(other.Signal, handler)` also removes the subscription when
the subscribing object is cleaned up.

The lower-level type-based `Events.Subscribe`, `SubscribeGlobal`, `Emit`,
`EmitGlobal`, `Queue`, and `QueueGlobal` APIs remain available. They observe the
payloads delivered to their local endpoint or global bus, including named signal
emissions, but sending an unnamed event does not emit any named signal or graph
port. `Context.Events` also supports ownerless global subscriptions; dispose
those subscriptions yourself.

Built-in events (all in `TypeOEngine.Typedeaf.Core.Engine.Events`):

| Event | Kind | Sent when |
|---|---|---|
| `ChildAddedEvent` | local, emitted by the parent | an object whose `IHasParent.Parent` implements `IHasEntities` finished initializing |
| `ChildRemovedEvent` | local, emitted by the parent | such a child was cleaned up or destroyed (after its own cleanup) |
| `SceneChangedEvent` | global | `SceneManager.SetScene` switched scenes, after `OnExit`/`OnEnter` |
| `GameStartedEvent` | global | everything is initialized, right before the game loop starts |
| `GameExitingEvent` | global | the loop stopped, before the game, services, hardware and modules are cleaned up |

These are exposed as `Scene.ChildAdded` / `ChildRemoved` and
`Entity.ChildAdded` / `ChildRemoved` through the `IHasEntities` contract,
`Scene.SceneChanged` (also on `SceneManager`), and `Game.GameStarted` /
`GameExiting`. Child notifications use the parent as `Sender`, with the child
available in the payload's `Child` property. Initial child creation precedes generated graph
subscriptions and is not replayed.

Custom `IHasEntities` implementations must expose both child signals as public
`[TypeOEvent]` properties so they are bound before initialization and visible in
the editor.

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