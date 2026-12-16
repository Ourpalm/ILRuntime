---
name: ilruntime-cli
description: Inspect a running ILRuntime Host, evaluate hotfix objects or methods, and debug C# source with breakpoints and stepping using ilruntime-cli.
---

# ILRuntime remote debugging

Use `ilruntime-cli status` first. Reuse the selected session. If disconnected, explicitly attach again.
Use `sessions` and `use ID` to switch. A connected Host stops broadcasting.

```sh
ilruntime-cli discover
ilruntime-cli attach --pid 1234
# Or attach directly with the actual TCP port
ilruntime-cli attach 127.0.0.1:56000
```

While running, start with a fully qualified static member. The Host must call
`DebugService.Pump()` each tick. Prefer fields. Getters and calls can change state.
Only invoke methods consistent with the user's intent. Never retry a timed-out call automatically.

```sh
ilruntime-cli eval 'Game.Manager.Instance.HP'
ilruntime-cli eval 'Game.Manager.GetPlayer(1)'
ilruntime-cli children 1 --limit 10
ilruntime-cli release 1
```

Use the returned ref, not the example number. Refs expire on stop, resume or disconnect.
Use matching local C# source and symbols for frame-specific questions.

```sh
ilruntime-cli break add Player.cs:128
# For a conditional stop, add --condition 'hp <= 0' to break add.
ilruntime-cli wait --timeout 30000
ilruntime-cli stack
ilruntime-cli locals
ilruntime-cli eval 'this.HP' --frame 0
ilruntime-cli step over
ilruntime-cli continue
```

Check binding before waiting. TypeNotFound waits for module loading.
Read JSON from stdout, errors from stderr. Use `ilruntime-cli COMMAND --help` for options.
Remove temporary breakpoints. Keep the session for follow-up work.
`detach` clears breakpoints and resumes the Host.
