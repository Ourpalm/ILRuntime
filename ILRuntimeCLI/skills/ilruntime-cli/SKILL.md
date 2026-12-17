---
name: ilruntime-cli
description: Use ilruntime-cli to inspect live ILRuntime values, evaluate C# hotfix expressions, set breakpoints, and step through code in a running application.
---

# Debug with ilruntime-cli

Start with `ilruntime-cli status`. Confirm the target and whether it is running or paused.
Reuse the session. To switch, run `ilruntime-cli sessions` then `ilruntime-cli use ID`.
Use `ilruntime-cli discover` for local Hosts or `ilruntime-cli discover --all` to include remote Hosts.
If disconnected, use `ilruntime-cli attach --pid PID`,
or connect directly with `ilruntime-cli attach HOST:PORT`.

## Inspect a value

While running, start from a fully qualified static member, e.g.
`ilruntime-cli eval "Game.Manager.Instance.HP"`. When paused, you can also use
`ilruntime-cli locals` and `ilruntime-cli eval "this.HP" --frame 0`.

Use `eval` for one expression or simple statement. For multiple statements, loops,
blocks, local functions or types, use `ilruntime-cli exec --file inspect.cs`.
Write top-level C# with imports first and types last. Return a value explicitly,
e.g. `ilruntime-cli exec "int Twice(int x) => x * 2; return Twice(3);"`.

- If JSON contains `data.ref`, pass that ID to `ilruntime-cli children REF --limit 10`.
  Use `ilruntime-cli release REF` when done. Use `ilruntime-cli release --all` only when all references in the session can be discarded. References expire on stop, resume or disconnect.
- Prefer fields. Getters and method calls can change state. Never automatically retry a timed-out call.

- Use `ilruntime-cli eval "var a = new int[]{2}; return a[0];"` or `eval --file inspect.cs` for compiled C# in the current hotfix domain. Frame variables are passed by value. Object mutations persist. Compiled snippets remain loaded until domain disposal.

## Inspect compiled methods

Use `ilruntime-cli disasm "Game.Player.Update"` for the active VM body and `--cil` for original CIL offsets.
Use fully qualified parameter types to select an overload. Only use `--compile` if changing JIT state is acceptable.
For NEO use `frame-layout "Game.Player.Update"` and `call-map "Game.Player.Update" --instruction 15`.
Use the zero-based index from the execution listing. Compare source and destination sizes with copiedBytes.

## Stop at a source line

1. Run `ilruntime-cli break add Player.cs:128 --condition "hp <= 0"`. Omit the condition for every hit.
2. Save `data.id`. If `data.binding` is `TypeNotFound`, use `ilruntime-cli break list` to check for `OK` before waiting.
3. Use `ilruntime-cli wait` if running, or `ilruntime-cli continue --wait` to resume until the next stop.
4. Inspect `ilruntime-cli stack` and locals. Use `ilruntime-cli step over` to advance one line.
5. Remove only your temporary breakpoints with `ilruntime-cli break remove ID`.
   Resume with `ilruntime-cli continue` if appropriate. Keep the session for follow-up work.

Use `ilruntime-cli COMMAND --help` for details. Debug commands return JSON on stdout and errors on stderr.
