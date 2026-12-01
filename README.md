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