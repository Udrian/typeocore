# typeocore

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