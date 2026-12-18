---
name: ilruntime-cli
description: Use ilruntime-cli to inspect, diagnose, and debug ILRuntime hotfix assemblies in a running application. Use it to check live values, trace unexpected behavior, or investigate how a hotfix method executes.
---

# Inspect and debug ILRuntime hotfix assemblies

`ilruntime-cli` is a command-line tool for investigating C# hotfix code loaded by a running application. You can inspect game state while the application runs, pause at a source line to trace a change, or run a short C# script to check many objects at once.

## Connect to the application

Check which application is selected and whether it is running or paused.

```sh
ilruntime-cli status
```

If disconnected, discover local applications and attach using the PID from the result. Replace `31880` with the actual PID.

```sh
ilruntime-cli discover
ilruntime-cli attach --pid 31880
```

To switch between existing sessions, run `ilruntime-cli sessions` and then `ilruntime-cli use ID`.

### If a session disappears between shell calls

If `attach` succeeds and `sessions` lists the session in the same call, but the next call reports `No session. Run attach.`, check that the target is still running. The shell may be stopping the session manager when the call ends.

On Windows, if the environment permits background processes and local WMI process creation, start the session manager once via WMI before attaching again. This worked in an agent that stopped shell child processes. WMI starts the manager through its provider, but process lifetime still depends on the host. Use the same Windows user, sign-in session, CLI build and `ILRUNTIME_CLI_PROFILE` as the agent. If the profile is set only in the shell, use the persistent terminal option below because WMI does not inherit that shell's environment.

```powershell
$exe = (Get-Command ilruntime-cli.exe -CommandType Application -ErrorAction Stop).Source
$result = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -ErrorAction Stop -Arguments @{
    CommandLine = "`"$exe`" --serve"
}
if ($result.ReturnValue -ne 0) {
    throw "Win32_Process.Create failed with code $($result.ReturnValue)"
}
$result.ProcessId
```

The returned PID identifies the manager. For `attach`, use the **application PID** from `discover`. If WMI is unavailable, run `ilruntime-cli --serve` in a persistent agent terminal or a separate PowerShell window and keep it open.

In the agent shell, run `ilruntime-cli attach --pid 31880` with the actual target PID. Run `ilruntime-cli status` in a **separate shell call** and compare `data.session` with the attach result. If they differ or the session is missing, report the failure before continuing. A new attachment cannot restore the previous session's breakpoints or object references.

When finished, run `ilruntime-cli detach` for your session. The manager exits after the last active session disconnects.

## Evaluate an expression

Pass one C# expression in quotes to `eval`. While the application runs, start from a fully qualified static member. The examples below assume your hotfix assembly exposes a player array named `Game.Team.Players`. Substitute names from your project.

Read the first player's HP. Array indices start at zero.

```sh
ilruntime-cli eval "Game.Team.Players[0].HP"
```

**Example response** (formatted for readability)

```json
{
  "schemaVersion": 1,
  "ok": true,
  "partial": false,
  "command": "eval",
  "session": 4,
  "phase": "complete",
  "execution": "completed",
  "engine": "lightweight",
  "data": {
    "kind": "scalar",
    "type": "System.Int32",
    "value": "90",
    "ref": null,
    "children": null
  },
  "output": [],
  "diagnostics": [],
  "durationMs": 12
}
```

Read `data.value` together with `data.type`. Here `"90"` represents an integer. You can also evaluate a calculation or a condition directly.

```sh
ilruntime-cli eval "Game.Team.Players[0].HP + 10"
ilruntime-cli eval "Game.Team.Players[0].HP <= 0"
```

## Browse an array and inspect a member

**1. Get the array.** If you don't know which element to inspect, evaluate the array itself.

```sh
ilruntime-cli eval "Game.Team.Players"
```

**Example `data`** (only the result is shown from here on)

```json
{"kind":"ref","type":"Game.Player[]","value":null,"ref":10,"children":null}
```

**2. List elements.** Pass the returned `data.ref` to `children` in the same session. Here the array reference is `10`. Use the IDs from your own results.

```sh
ilruntime-cli children 10 --offset 0 --limit 2
```

**Example `data`**

```json
{
  "total": 3,
  "items": [
    {"name":"[0]","item":{"type":"Game.Player","value":null,"ref":11,"children":null}},
    {"name":"[1]","item":{"type":"Game.Player","value":null,"ref":12,"children":null}}
  ]
}
```

The array has three elements. This page contains two. To see the last element, run `ilruntime-cli children 10 --offset 2 --limit 1`.

**3. Inspect the first player.** The first entry's `item.ref` is `11`. Use it to list that player's fields and properties.

```sh
ilruntime-cli children 11
```

**Example `data`**

```json
{
  "total": 2,
  "items": [
    {"name":"Name","item":{"type":"System.String","value":"Ada","ref":null,"children":null}},
    {"name":"HP","item":{"type":"System.Int32","value":"90","ref":null,"children":null}}
  ]
}
```

For a nested object, follow its `item.ref` the same way. To request both array elements and their members in one call, use the following shortcut when starting a new inspection.

```sh
ilruntime-cli eval "Game.Team.Players" --depth 2 --limit 2
```

**4. Release references** when finished. Release each ID you obtained, including any from additional pages. References expire on stop, resume or disconnect.

```sh
ilruntime-cli release 11
ilruntime-cli release 12
ilruntime-cli release 10
```

## Find where a value changes

Set a breakpoint on the line that updates HP. Replace the file and line with your source location. Save the returned `data.id`.

```sh
ilruntime-cli break add Player.cs:128
```

If running, use `ilruntime-cli wait`. If paused and ready to resume, use `ilruntime-cli continue --wait`. At the stop, inspect the caller and local variables. In an instance method, compare HP before and after stepping over the line.

```sh
ilruntime-cli stack
ilruntime-cli locals
ilruntime-cli eval "this.HP"
ilruntime-cli step over
ilruntime-cli eval "this.HP"
```

Remove your temporary breakpoint with `ilruntime-cli break remove ID`. Run `ilruntime-cli continue` when ready to resume.

## Report individual findings and return a count

Use `exec` when you want to scan the array once and see which players have zero or negative HP. Use `Report.WriteLine` for a progress message, `Report.Row` for each matching player and `return` for the total. Save this C# script as `inspect.cs`.

```csharp
var players = Game.Team.Players;
var count = 0;
Report.WriteLine("Checking player HP");
for (int i = 0; i < players.Length; i++)
{
    var player = players[i];
    if (player == null) continue;
    int hp = player.HP;
    if (hp > 0) continue;
    Report.Row(("index", i), ("name", player.Name), ("hp", hp));
    count++;
}
return count;
```

Check the script without running it.

```sh
ilruntime-cli exec --file inspect.cs --check
```

After the check succeeds, run the script.

```sh
ilruntime-cli exec --file inspect.cs
```

**Example response excerpt** for one match at index `1`

```json
{
  "output": [
    {"kind":"text","text":"Checking player HP"},
    {"kind":"row","fields":{"index":1,"name":"Bo","hp":0}}
  ],
  "data": {"kind":"scalar","type":"System.Int32","value":"1","ref":null,"children":null}
}
```

Read `output` in order. Here `output[1].fields.hp` is the player's numeric HP, and `data.value` is the count as a string. Give each field in a row a unique name. Values can be `null`, strings, booleans or 32-bit integers. Convert larger IDs to strings explicitly.

If the script throws, check `output` for records written before the failure. If the next record would exceed the 64 KiB budget, `exec` returns `OUTPUT_LIMIT` with the preceding records. For large scans, report only matches or return a summary. See `ilruntime-cli exec --help` for input options.

## Use Bash pipelines for one-off checks

Run these commands in the same Bash script with jq installed. The examples use three players with HP values 90, 0 and -5.

**Read one value.** This prints `90`. The shell stops if the CLI fails or jq rejects an incomplete response.

```bash
set -eu -o pipefail
ilruntime-cli eval 'Game.Team.Players[0].HP' |
  jq -er 'if .ok and .partial == false and .data.kind == "scalar"
          then .data.value else error(tostring) end'
```

**Scan the array once.** Send multiline C# through `--stdin`. Quoting `CS` prevents Bash from expanding variables in the C# source. Save the JSON in `report` and print the number of matches, here `2`.

```bash
if report=$(ilruntime-cli exec --stdin <<'CS'
var players = Game.Team.Players;
Report.WriteLine("Checking " + players.Length + " players");
var count = 0;
for (int i = 0; i < players.Length; i++)
{
    var player = players[i];
    if (player == null) continue;
    int hp = player.HP;
    if (hp > 0) continue;
    Report.Row(("index", i), ("name", player.Name), ("hp", hp));
    count++;
}
return count;
CS
); then
  printf '%s\n' "$report" | jq -er 'if .ok and .partial == false then .data.value else error(tostring) end'
else
  printf '%s\n' "$report" >&2
  exit 1
fi
```

**Reuse the result.** Print the progress message and sort the rows by HP. The three columns are array index, name and HP.

```bash
printf '%s\n' "$report" | jq -r '.output[] | select(.kind == "text") | .text'
printf '%s\n' "$report" |
  jq -r '[.output[] | select(.kind == "row") | .fields]
         | sort_by(.hp)[] | [.index, .name, .hp] | @tsv'
```

**Example output**

```text
Checking 3 players
2	Cy	-5
1	Bo	0
```

## Read incomplete results and failures

For `eval` and `exec`, read JSON from stdout even on a nonzero exit. If `partial` is true, check `error` and `childrenError` before using expanded values. An unreadable member has an unknown value.

If `ok` is false, check `execution`, `code` and `message`. Use `diagnostics` to locate compilation errors. Getters, calls and scripts can change state. Never replay a request automatically after a timeout or disconnect.

## Find more commands

Use the command-specific help for options and examples.

```sh
ilruntime-cli --help
ilruntime-cli eval --help
ilruntime-cli children --help
ilruntime-cli exec --help
ilruntime-cli break add --help
```

## Troubleshoot unexplained execution behavior

If source code, live values and stepping still do not explain a result, use `disasm` to inspect the instructions the VM executes.

```sh
ilruntime-cli disasm "Game.Player.Update"
ilruntime-cli disasm "Game.Player.Update" --offset 10 --limit 5 --json
```

Check the header or JSON `data.mode`. Use `--json` for raw operands and source locations, or `--cil` to compare the original CIL. In NEO, `[fp, #N]` denotes a frame byte offset. For a suspected `ref` or `out` writeback problem, use `frame-layout` to locate the slot and `call-map --instruction N` with the decimal call index from the caller's default listing.
