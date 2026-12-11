# typeocore

## Logic components

Select Logic when creating a component type in TypeDitor. Logic components derive
from `TypeOEngine.Typedeaf.Core.Logic`, can be children of Entities, Scenes or the Game
(including derived types), and cannot have children themselves.
Implement `Update(double dt)`, `InternalInitialize()` and `Cleanup()` in the
editable source file. Derived logic types call their base lifecycle methods.
Designer-managed initialization applies properties in the generated partial file.

Child logic is created through the parent's `Logics` manager and the context's
`CreateLogic` path, with stable component IDs. Public logic children are exposed
as generated properties, and inherited logic children support property overrides
and removal. `Pause` skips updates without removing the logic.

## Scene lifecycle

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