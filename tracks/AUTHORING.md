# Writing lessons

A track is a folder. Nothing is registered anywhere: drop files in and refresh.

```
tracks/
  csharp/
    track.json                    { "title", "language", "tagline", "category", "icon", "order" }
    01-first-steps/
      module.json                 { "title", "summary" }
      01-hello-world.json         a lesson
      06-boss.json                a lesson with "kind": "boss"
```

Folder and file names are lowercase letters, digits and dashes, and sort in teaching order.
`tracks/csharp/01-first-steps/01-hello-world.json` is the reference lesson: it uses every step type.

After any change run the self-test. It lints every step and runs every reference solution
through the real grader:

```
dojo validate                     everything
dojo validate 03-methods          only keys containing this text
dojo validate --puzzles           also hunt for unfair drag puzzles (slow)
```

`--puzzles` takes each `order` and `blanks` step whose code runs as a program on its own, tries
the arrangements the app would mark wrong, and warns about any that compile and print the same
thing. Fix a warning by listing the arrangement in `also`, accepting the extra token, or changing
the code so only one arrangement gives the stated output. Steps whose code is a fragment or prints
nothing cannot be checked this way. Write the prompt in learner language: say "the tests", never
"the harness".

## Lesson file

```json
{
  "title": "Hello, World",
  "summary": "One sentence shown on the map.",
  "minutes": 8,
  "kind": "lesson",
  "steps": [ ... ]
}
```

`kind` is `"lesson"` (default) or `"boss"` (the challenge that closes a module).

**Multi-line text.** Any of `body`, `prompt`, `code`, `starter`, `solution`, `template`, `explain`,
`expect`, `stdin`, `expectContains` (and `answer` on a predict step) may be an array of lines
instead of one string. Prefer arrays for anything longer than one line.

**Markdown** works in `body`, `prompt`, `explain`, hints, mcq options, and match/sort labels:
`**bold**`, `*italic*`, `` `code` ``, fenced code blocks (```` ```csharp ````, ```` ```text ````),
`-` and `1.` lists, `#`/`##`/`###` headings, tables, and `> **Tip:** ...` callouts.

Every exercise step may carry `"explain"` (shown after answering) and `"hints": ["...", "..."]`
(revealed one at a time, each costs a little XP). Write hints from gentle nudge to near-answer.

## Step types

### learn — teaching card
```json
{ "type": "learn", "title": "Variables", "body": ["Markdown...", "```csharp", "int x = 5;", "```"] }
```
Keep cards short: one idea, one code sample. Follow each card with exercises that use it.

**`"toolkit"` — a senior's toolkit card.** Every module should have one (see docs/QUALITY.md, rule 2): the
commands or APIs someone experienced reaches for, each with what it is for, the flags that matter and a real
example. It renders as a card with a copy button per entry. Follow it with quick drills (match a flag to its
meaning, fill in a command, predict its output) so the commands stick.

```json
{ "type": "learn", "title": "Senior's toolkit: history", "body": "One sentence on when you reach for these.",
  "toolkit": [
    { "cmd": "git log --oneline --graph --all", "what": "See every branch and how they join.",
      "flags": [["--graph", "draw the branch lines"], ["--all", "every ref, not just HEAD"]],
      "example": "git log --oneline --graph --all --since=2.weeks", "when": "before a rebase or merge", "lang": "bash" } ] }
```

`lang` (default `bash`) picks the highlighting: `bash`, `powershell`, `csharp`, `python`, `typescript`, `sql`, `yaml`.

A learn card can carry a visualizer that runs for real under the text. `dojo validate` runs each one
and fails the lesson if it does not compile or run.

**`"trace"` — Code in motion.** Steps through a program line by line: the current line, every
variable (arrays and lists drawn as boxes), the call stack (recursion shows as frames) and the output.
The learner can play it, step it with ← →, and scrub backwards.
```json
{ "type": "learn", "title": "Accumulating", "body": ["..."],
  "trace": { "code": ["var sum = 0;", "for (var i = 1; i <= 4; i++)", "    sum += i;", "Console.WriteLine(sum);"], "stdin": "optional" } }
```
Top-level statements; local functions and types after them are fine. Keep it small: tracing stops after
800 steps. Deterministic, like all code.

An optional `"view"` draws the algorithm's shape above the code from the traced variables (`ui/traceviews.js`):
`"array"` + `"pointers"` + `"window"` (index markers and an inclusive range on an array or string), `"arrays"` (several),
`"stack"`, `"queue"` (Queue, LinkedList as a deque, or a List), `"table"` + `"cell"` + `"labels"`/`"cols"` (a 2D or jagged
array filling in, e.g. a DP table), `"heap"` (a PriorityQueue drawn as its 4-ary heap), `"forest"` (a union-find parent
array), `"chains"` (linked lists whose `ToString()` is `1 -> 2 -> 3`) and `"calls"` + `"args"` (the recursion tree of a
local function). `dojo validate` fails a view that names a variable the trace never shows.
```json
"trace": { "code": ["..."], "view": { "array": "nums", "pointers": ["lo", "hi"], "calls": "Backtrack", "args": ["start", "path"] } }
```

**`"pytrace"` / `"tstrace"` — Code in motion for Python and TypeScript.** Steps through a program with every frame's
names on the left and the objects they point to on the right, joined by arrows: two names for one list share one box,
so aliasing, mutation, mutable defaults, closures (`captured`) and generators (`yields`) are visible. Python is traced
with `sys.settrace` (`server/intel/pytrace.py`); TypeScript runs in Node and is traced with the real V8 debugger
(`server/intel/tstrace.js`). 800 steps at most.
```json
"pytrace": { "code": ["a = [1, 2]", "b = a", "b.append(3)", "print(a)"], "stdin": "optional" }
"tstrace": { "code": ["const a: number[] = [1];", "const b = a;", "b.push(2);"] }
```

**`"eventloop"` — the event loop, recorded from a real run (TypeScript).** The call stack, the microtask queue (promise
callbacks, resumption after `await`, `queueMicrotask`), the macrotask queue (`setTimeout`, `setInterval`,
`setImmediate`), `process.nextTick` and the console, replayed one event at a time with a sentence saying why
(`server/intel/evloop.js`, using `v8.promiseHooks`). Timers really wait, so keep delays to a few ms. No top-level
`await`: put it in `async function main()`. Give `"expect"` (the output in order) and `dojo validate` checks it.
```json
"eventloop": { "code": ["console.log('A');", "setTimeout(() => console.log('C'), 0);", "Promise.resolve().then(() => console.log('B'));"], "expect": ["A", "B", "C"] }
```
`dojo validate` runs every visualizer card and fails it if the code crashes (`"expectError": true` allows that).

**`"interleave"` — Threads in motion (C#).** Runs real threads under a deterministic scheduler (`server/Interleave.cs`) and draws
them as swim lanes over time, like a profiler: each step a thread took (read, write, lock, unlock, atomic, statement), when it was
blocked on a lock or semaphore, which locks it held, and the shared values as a row under the lanes. The learner plays and scrubs,
picks which thread runs next at any step (the program re-runs with that schedule), picks a preset schedule, and presses **Try every
interleaving** to see every outcome the code can produce with an example of each. Deadlocks are detected and described. The thread
bodies and `code` are rewritten with Roslyn so that every statement, loop test, `lock` enter/exit, `SemaphoreSlim.Wait()`/`Release()`
and the read and the write of a read-modify-write on shared state (`count++`, `balance -= x`, `total = total + x`) are switch points;
statements that touch only locals are not branched on when exploring (partial-order reduction), and when there are too many schedules
the search falls back to "up to 2 preemptions", as CHESS and Coyote do. It cannot show CPU memory reordering; say so when it matters.
```json
"interleave": {
  "setup": ["int count = 0;"],                       // shared state, runs first (top-level locals the threads capture)
  "threads": [ { "name": "T1", "code": ["count++;"] }, { "name": "T2", "code": ["count++;"] } ],   // 1 to 4 threads
  "code": ["class Counter { ... }"],                 // optional types and methods the threads call (also instrumented)
  "watch": ["count"],                                // optional; default: the setup locals that are not lock objects
  "result": "count", "expect": "2",                  // the outcome shown at the end; expect colours good and bad outcomes
  "resultLabel": "the count",                        // optional words for the result (use it when result is $"..." text)
  "schedules": [ { "name": "Lost update", "pick": [0, 1, 0, 1], "expect": "1" } ],   // presets: thread index per step
  "outcomes": ["1", "2"]                             // optional: dojo validate checks exploring finds exactly these
}
```
Thread bodies are synchronous (no `await`); a thread that blocks on something the scheduler does not model (a raw `Monitor.Enter`,
I/O) is reported as stuck. Keep examples small: 240 steps per run at most.

**`"interleavings"` on a code step — graded under every interleaving.** The learner writes the shared class (`code`); the step's
scenario runs it on the threads above under every interleaving, and the step passes when every outcome is in `expect` (a string or an
array) and none deadlocks. A failure shows the breaking interleaving as text and draws it on the timeline in the results. Give an
array of scenarios to check several. `coldOf` copies `interleavings` too. Make the racy starter fail (validate warns if it passes).
```json
"interleavings": { "title": "Two hits at once", "setup": ["var counter = new HitCounter();"],
  "threads": [ { "name": "T1", "code": ["counter.Record();"] }, { "name": "T2", "code": ["counter.Record();"] } ],
  "result": "counter.Total", "expect": "2" }
```

**`"linq"` — LINQ in motion.** Runs a query with every operator tapped and replays items flowing
through each stage, showing streaming (`Where`, `Select`) against buffering (`OrderBy`, `GroupBy`).
```json
"linq": { "source": "new[] { 5, 3, 8, 1 }", "query": ".Where(n => n > 2).OrderBy(n => n)", "setup": "record Order(string Name);" }
```
`setup` is optional C# type declarations. At most 8 operators; keep sources to about a dozen items.

**`"regex"` — a live regex card.** A small regex lab under the text: the pattern coloured by part, the text with
every match and group highlighted by real .NET `Regex`, an "Explain this pattern" tree, and (with `"debug": true`)
the step debugger that shows the engine trying, failing and backtracking. The learner can edit everything and
open it in the full lab (`#/labs/regex`).
```json
"regex": { "pattern": "(?<y>\\d{4})-(?<m>\\d{2})", "flags": "m", "text": ["line one 2026-11", "line two"], "replace": "${m}/${y}", "debug": true }
```
`flags` are letters: `i` IgnoreCase, `m` Multiline, `s` Singleline, `x` IgnorePatternWhitespace, `n` ExplicitCapture.
`text` may be an array of lines. `replace` (optional) shows the replacement result. `dojo validate` fails a card whose
pattern does not parse in .NET.

**`"pspipe"` — the PowerShell object pipeline, stage by stage.** One command per stage; under it, the objects that flow out
of it as cards with their type and properties. `reads` highlights the properties the command used, `dropped` shows the
objects it filtered out (faded), and the optional `text` is what a text pipeline (bash) would carry instead. The data is
not run: author it from real `pwsh` output (`ui/pspipe.js`).
```json
"pspipe": { "stages": [ { "cmd": "Get-ChildItem ./logs -File", "type": "System.IO.FileInfo", "objects": [ { "Name": "a.log", "Length": 512 } ] },
                        { "cmd": "Where-Object Length -gt 1KB", "reads": ["Length"], "objects": [], "dropped": ["a.log"], "note": "..." } ],
            "text": ["optional lines"] }
```

### regex — write a pattern, checked by .NET
The learner types a pattern (and may toggle flags, and type a replacement). While they type, every sample the
checks use is shown with what .NET finds in it. **Run checks** grades it on the server with
`System.Text.RegularExpressions` and a 250 ms match timeout; each failed check shows its input highlighted.
```json
{ "type": "regex", "title": "Ticket keys", "prompt": "Find every key like `OPS-311` ...",
  "flags": "", "starter": "", "solution": "\\b[A-Z]{2,5}-\\d+\\b",
  "tests": {
    "match":    ["OPS-7"],                         "reject": ["ops-7", "TOOLONG-1"],
    "find":     ["see OPS-7 now"],                 "noFind": ["no key here"],
    "all":      [{ "input": "OPS-1 and PAY-22", "matches": ["OPS-1", "PAY-22"] }],
    "captures": [{ "input": "OPS-1", "groups": { "1": "OPS", "num": "1" }, "match": 0 }],
    "replace":  [{ "input": "a,b", "output": "a;b" }],
    "split":    [{ "input": "a, b,c", "parts": ["a", "b", "c"] }],
    "fast":     [{ "repeat": "a", "times": 5000, "suffix": "!" }]
  } }
```

| Test | Passes when |
|---|---|
| `match` / `reject` | the pattern matches / does not match the **whole** string (like Python's `re.fullmatch`; the learner need not write `^...$`) |
| `find` / `noFind` | there is a match somewhere / no match anywhere (`Regex.IsMatch`) |
| `all` | `Regex.Matches` gives exactly these values, in order |
| `captures` | in match number `match` (default 0), each group (by number or name) has this value; `null` means the group must not take part |
| `replace` | `Regex.Replace(input, replacement)` gives `output` |
| `split` | `Regex.Split(input)` gives `parts` |
| `fast` | the pattern answers within the timeout on this (long) input: catastrophic backtracking fails it |

Any input may be a string, an array of lines, or `{ "repeat": "ab", "times": 3000, "prefix": "", "suffix": "!" }`.

Other fields:
- `flags` (letters as above) is where the step starts; the learner may change them unless `"lockFlags": true`.
  `solutionFlags` overrides `flags` for the reference.
- Replace steps: the learner types the replacement too, and `solutionReplacement` is the reference. Or give a fixed
  `"replacement"` and only the pattern is the learner's. `starterReplacement` pre-fills the box.
- `require` / `forbid`: `[{ "pattern": "...", "message": "..." }]` regexes run on the **pattern text** ("uses a lazy
  quantifier", "no `.*`"). `maxLength` caps the pattern length (golf).
- `nonBacktracking: true` compiles with `RegexOptions.NonBacktracking`; `timeoutMs` (50-2000) changes the timeout.
- Hints, `explain` and "Show answer" work as on other steps; the answer fills in `solution` (and its flags/replacement).

`dojo validate` runs the reference through the same grader, and fails the step if it does not pass, or if the empty
pattern or `.*` would pass too (warns for `.+` and `\w+`). Give every step at least one `reject` or `noFind` (or exact
`all`/`captures`/`replace` results), so a lazy pattern cannot slip through. Write `solution` as a JSON string: every
backslash doubled (`"\\d+"` is the pattern `\d+`).

### mcq — multiple choice
```json
{ "type": "mcq", "prompt": "Which ...?", "code": "optional code shown under the prompt",
  "options": ["A", "B", "C"], "answer": 0, "explain": "Why." }
```
`answer` is the zero-based index of the correct option, or an array of indexes for
"select all that apply". Options are shuffled unless `"shuffle": false`.

### predict — type what the program prints
```json
{ "type": "predict", "prompt": "What does this print?", "code": ["int x = 2;", "Console.WriteLine(x * 3);"],
  "answer": "6", "accept": ["6.0"], "explain": "..." }
```
`answer` must be the exact output (case matters; trailing whitespace does not). `accept` lists
other answers to allow. `dojo validate` runs the code and fails if it does not print `answer`.
If the code reads input, give it `"stdin"`. If the code is a fragment that cannot run on its own,
add `"verify": false`. On `predict` and `mcq` steps, `"lang"` (for example `"powershell"` or `"text"`) sets the
highlighting of `code` when it is not the track's language; such answers are not run by `dojo validate`, so check them
in the real tool yourself.

### order — drag lines into the right order
```json
{ "type": "order", "prompt": "Arrange the lines so that ...", "lines": ["line 1", "line 2", "line 3"],
  "also": [["line 2", "line 1", "line 3"]] }
```
`lines` is the correct order; the app shuffles them. Leading spaces are kept, so indent as real code.
There must be exactly one correct order unless you list the others in `also`. Two identical lines are fine.

### blanks — drag tokens into gaps in code
```json
{ "type": "blanks", "prompt": "Complete the loop.", "code": ["for (int i = 0; i __1__ 3; i__2__)", "    Console.WriteLine(i);"],
  "blanks": ["<", "++"], "bank": ["<=", "--", "=="] }
```
`__1__`, `__2__`, ... mark the gaps; `blanks[0]` fills `__1__`. An entry may be an array of
acceptable tokens (`["<", "!="]`); the first one goes in the bank. `bank` adds wrong tokens.

### match — drag each answer onto its partner
```json
{ "type": "match", "prompt": "Match each type to a value it can hold.",
  "pairs": [["`int`", "`42`"], ["`string`", "`\"hi\"`"], ["`bool`", "`true`"]] }
```
Left sides stay put, right sides are shuffled. Right sides must be unique. 3 to 6 pairs.

### sort — drag items into buckets
```json
{ "type": "sort", "prompt": "Value type or reference type?", "buckets": ["Value type", "Reference type"],
  "items": [["`int`", 0], ["`string`", 1], ["`bool`", 0], ["`List<int>`", 1]] }
```
Each item is `[label, bucketIndex]`. 2 to 4 buckets, 4 to 8 items.

### code — write and run real code
```json
{
  "type": "code",
  "mode": "write",
  "title": "Sum to n",
  "prompt": "Markdown description of the task, with an example.",
  "starter": "what the editor starts with",
  "solution": "reference solution; `dojo validate` proves it passes",
  "hints": ["...", "..."],

  "tests":    [{ "name": "adds two numbers", "stdin": "2\n3\n", "expect": "5" }],
  "template": ["{{CODE}}", "Dojo.Eq(\"Add(2, 3)\", 5, Add(2, 3));"],
  "require":  [{ "pattern": "\\bforeach\\b", "message": "Uses a foreach loop" }],
  "forbid":   [{ "pattern": "\\.Sum\\(", "message": "Does not call Sum()" }]
}
```
`mode` is `"write"` (default) or `"fix"` (the starter is broken code to repair).

There are three ways to grade, and they combine:

1. **`tests`** — the learner writes a whole program. Each test runs it with `stdin` and compares
   what it prints to `expect` (or checks it contains `expectContains`). Trailing whitespace is
   ignored. Use this for early lessons and anything about console input/output.

2. **`template`** — a hidden harness wrapped around the learner's code. `{{CODE}}` must sit on a
   line of its own. The harness calls the helpers below; each call becomes one row in the results.
   Use this when the learner writes a method or a type rather than a program.

   C# requires top-level statements to come *before* type declarations, so:
   - learner writes **methods** (top-level functions): put `{{CODE}}` **first**, then the checks.
   - learner writes **classes, records, structs, enums, interfaces**: put the checks **first**, then `{{CODE}}`.

   Tell the learner the exact names and signatures the harness expects.

3. **`require` / `forbid`** — regexes tested against the source with comments and string contents
   removed. Each rule shows as a results row labelled with `message`.

With no `tests` and no checks in a template, the step passes when the program compiles and exits cleanly.

Harness helpers (class `Dojo`, always available):

| Call | Passes when |
|---|---|
| `Dojo.Eq("name", expected, actual)` | values are equal; sequences compare item by item |
| `Dojo.Check("name", condition, "detail shown on failure")` | the condition is true |
| `Dojo.Throws<TException>("name", () => ...)` | the action throws that exception type |
| `Dojo.Capture(() => ...)` | returns the text the action printed (use inside `Eq`) |
| `Dojo.Try("name", () => { ... })` | runs a block; an exception becomes one failed row instead of a crash |
| `await Dojo.ThrowsAsync<TException>("name", async () => ...)` | awaiting the action throws that exception type |
| `await Dojo.TryAsync("name", async () => { ... })` | async version of `Try` |

Name each check as the learner would read it: `"Add(2, 3) returns 5"`, not `"test1"`.

Things that catch authors out:

- `Dojo.Eq` needs both sides to have the same static type. To compare against a `List<int>`, write
  the expected value as `new List<int> { 2, 4 }`, not `new[] { 2, 4 }`.
- `Dojo.Try` adds no row when its body succeeds, only when it throws. Put a `Dojo.Eq` or
  `Dojo.Check` inside it.
- Harness variables share a scope with the learner's top-level code. Prefix yours (`dojoInput`)
  where a clash is plausible.
- Learner methods are top-level local functions, which C# does not allow to be overloaded. To
  exercise overloads, have the learner write a static class.
- Output comparison ignores trailing spaces on each line and blank lines at the end. Leading and
  interior spaces count.
- A `require` / `forbid` regex sees code inside the `{ }` of an interpolated string, but not the
  contents of ordinary strings or comments.
- In a table cell, write a literal pipe as `\|`.

### terminal — a real shell, graded by its real state

The learner gets a real Linux shell in a throwaway Docker container, set up with a scenario. They type real
commands (`git`, `grep`, `sed`, `jq`, ...) in the same in-page terminal the live labs use, and **Check** (Ctrl+Enter)
runs the step's checks inside the container against whatever state they left behind. Use it whenever the skill is
"type the right commands": Git, the shell, text tools, editors-by-command, Docker and Kubernetes CLIs later.
`tracks/git/02-history-and-undo` and `tracks/linux/02-files-and-text` are the reference modules.

```json
{
  "type": "terminal",
  "title": "Amend, then revert",
  "prompt": ["`~/shop` is pushed up to ...", "", "1. ...", "2. ..."],
  "setup": ["revert.sh", "echo extra setup commands work too"],
  "checks": [
    { "name": "the newest commit is the revert",
      "cmd": "cd ~/shop && git log -1 --format=%s",
      "expectOutput": "Revert \"Enable experimental cache\"",
      "fail": "The newest commit should be the revert. `git log --oneline` shows what you have." },
    { "name": "the working tree is clean", "cmd": "cd ~/shop && test -z \"$(git status --porcelain)\"" }
  ],
  "hints": ["a nudge", "closer", "nearly the answer"],
  "solution": ["cd ~/shop", "git add CHANGELOG.md", "git commit --amend -m \"Fix typo in README\""],
  "explain": "Shown after passing."
}
```

| Field | Meaning |
|---|---|
| `image` | Image folder under `netlabs/images` (default `"shell"`, built as `dojo-shell:latest` on first use). |
| `network` | `true` gives the container a network (default: none at all). Only for steps that need one. |
| `setup` | Lines of bash, run **as root** in `/home/learner` (with `HOME=/home/learner`) under `set -e -o pipefail` before the learner gets the prompt. A line that is just a `.sh` file name (`revert.sh` or `files/revert.sh`) runs that script from the **module's `files/` folder**, which is copied to `/opt/dojo/files` (`$DOJO_FILES`) in every container. Afterwards the home folder is handed to the learner (`chown -R`). |
| `checks` | Run in order with `docker exec`, as the learner in `/home/learner` (`"user": "root"` when a check needs root). Each one passes when all of its expectations hold: `expectExit` (a number), `expectOutput` (stdout, trailing whitespace ignored), `expectContains` (a string, or an array of strings that must all appear), `expectMatch` (a regex, multiline). With none of them, it passes when the command exits 0. `fail` is shown when it fails, followed by what the command printed (`"quiet": true` hides that). Names must be unique. |
| `solution` | The commands an expert would type, one per line. Shown by "Show answer", each with a **Type it** button; `dojo validate` runs them. |
| `hints`, `explain`, `title` | As on every step. Hints are expected (the validator warns without them). |

The machine: Debian 13 (trixie) slim with `git` 2.47 (identity "Dojo Learner", default branch `main`), `vim` 9.1, `nano`, `less`,
`curl`, `jq`, `rg` (ripgrep), `fd`, `tree`, `procps`, `iproute2`, `lsof`, `strace`, `sysstat`, `psmisc`, `file`, `unzip`,
`python3`, `sqlite3`, `man`, `tmux`, `ssh`, `dig`, `make`, `shellcheck`, `crontab` (it checks the syntax on install), `systemd-analyze`
(`calendar` and `verify` work offline; there is no running systemd or journald), `setfacl`/`getfacl`, `column`, a learner user with password-less `sudo`, and a prompt with the Git branch. The
dockerfile is `netlabs/images/shell/Dockerfile`. Images under `netlabs/images` carry a label with a hash of their folder
(`code-dojo.context`, server/DockerImage.cs): change the Dockerfile or any file it copies and the image is rebuilt in the
background the next time it is used (Docker's layer cache keeps that quick).

**Live labs** (`netlabs/labs/<id>/`) use the same line-based terminal on hosts of any image (the toolbox, or public
images such as Alpine-based ones with only BusyBox `sh`). Nothing has to be baked into a lab's image: each terminal
starts with the stand-ins of `dojo-linerc` (sent along by server/NetLabs.cs, read as bash's `--rcfile` after the host's
own `~/.bashrc`, or as `$ENV` for `sh`), with `PAGER=cat`, `GIT_PAGER=cat`, `MANPAGER=cat` and `SYSTEMD_PAGER=` set. So
`nano /etc/hosts` opens the page editor there too, as the container's own user (`sudoedit`, or the editor's "as root"
box, saves as root). Files in the read-only `/lab` mount cannot be saved; say so in the lesson if learners edit there.

**Docker and Kubernetes machines.** Three more image folders run a real container runtime *inside* the step's
container. They are privileged (the runtime needs it) but still have **no network**, so every image a scenario uses is
pre-seeded in the image folder's Dockerfile. Each folder's `dojo-step.json` sets the container's limits (memory, CPUs,
processes), `privileged`, `exclusive` (only one such machine runs at a time; another one opening makes the idle one
go away) and the text the page shows while it starts.

| `image` | What runs inside | Startup | Seeded images |
|---|---|---|---|
| `docker` | Docker Engine 29 with Compose v5 and Buildx (Docker-in-Docker, Alpine-based learner shell) | ~2 s | `alpine:3.24`, `busybox:1.37` |
| `docker-dotnet` | the same, for the .NET project steps | 10-30 s (loads the SDK) | plus `mcr.microsoft.com/dotnet/sdk:10.0-alpine`, `aspnet:10.0-alpine`, `postgres:17-alpine` |
| `k8s` | a one-node Kubernetes 1.37 cluster (k3s) with `kubectl` (alias `k`), CoreDNS, NetworkPolicy enforcement and local-path storage; Gateway API v1.7 CRDs on request | ~12 s | `busybox:1.37`, `traefik/whoami:v1.11` |

- Docker scenarios start with `dojo-docker-up` (the modules' `files/lib.sh` does it); `docker-dotnet` scenarios set
  `DOJO_SEEDS="dotnet-sdk dotnet-aspnet postgres"` (only what they need) before sourcing `lib.sh`.
- Kubernetes scenarios start the cluster with `dojo-cluster up` (`lib.sh` again; set `DOJO_CLUSTER_ARGS=--gateway-api`
  first for the Gateway API CRDs). Lines the setup prints as `dojo: ...` are shown on the page as start-up progress.
- Write checks against real state with `docker inspect -f`, `docker compose config --format json | jq`,
  `kubectl get -o jsonpath`, `kubectl auth can-i` and the like, and give each one a `fail` message that names the
  command to look with. Wait inside a check (`kubectl rollout status --timeout=30s`, `curl --retry`) rather than
  hoping the state has settled: a check has 30 seconds.
- A pod that crashes quickly still has `kubectl logs --previous` (the cluster keeps three dead containers per
  container). There is no metrics-server, so `kubectl top` and HPA scaling cannot be shown live.

Writing good scenarios:

- **Write the scenario as a script** in the module's `files/` folder (`files/lib.sh` in every Git module has helpers for
  commits with fixed dates and teammate authors, `publish` for a bare `origin` in `/srv/git`, and `teammate` for a
  second clone that pushes behind the learner's back). Keep values the checks need (a hash to get back to) **outside** the
  learner's home, in `/opt/dojo/state/`.
- **Check the result, not the keystrokes.** Compare with what the right command gives on the same data
  (`diff <(sort data | uniq -c | sort -rn) ~/answers/top.txt`), or with Git's real state (`git rev-parse`, `git log
  --format=%s`, `git status --porcelain`). Then any correct way passes.
- Answers that are files under the home folder (`~/answers/requests.txt`) make "what is the number?" questions checkable.
- The in-page terminal is line based: full-screen programs (`vim`, `nano`, `less`, `top`, `tmux`) do not draw in it.
  Stand-ins take their place (`netlabs/images/shell/dojo-linerc`, shared with the live labs): `nano FILE`, `vim FILE`,
  `vi FILE`, `sudoedit FILE` (and `sudo nano FILE`) open FILE in an **editor on the page** (Save writes it back into the
  container, keeping its owner and permissions; the terminal's **Open file…** button does the same for any path);
  `less`, `more`, `man` and every pager print plain text; `top` prints one snapshot; `crontab -e` explains the pipe
  method; `tmux` prints a note. Git never opens an
  editor (a prepared message is kept; a plain `git commit` asks for `-m`). Prompts may say "edit the file", but checks
  must not depend on the editor: prefer edits any tool can make, and teach the commands too:
  `sed -i`, `cat > file <<'EOF'`, `git checkout --ours`, real Vim in Ex mode (`vim -es -c '%s/a/b/g' -c x file` runs; plain
  `vim` does not), and `GIT_SEQUENCE_EDITOR=:` (or a `sed -i` on the todo list) for `git rebase -i`. `git add -p` works:
  its questions are line based. Keystroke practice for Vim and nano belongs in the trainer: a `lab` step with `"lab": "vim"`.
- A `solution` is typed one line at a time, like the learner would, so a command that stops on purpose (a revert
  that conflicts) does not end it.

What happens around it: one container per (lesson, step), started when the step opens and reused while the learner
stays. **Reset scenario** throws it away and runs the setup again. It is removed when the learner leaves the step or
the lesson (or closes the tab), after 5 minutes with no terminal attached, after 30 minutes without a keystroke or a
check, and when the server stops. At most 4 run at once (the oldest idle one makes room), each limited to 512 MB, one
CPU and 256 processes, without a network unless `"network": true`. Every container carries the label
`code-dojo.termstep=<server instance>`, and the dojo only ever removes containers with its own label. Without Docker
the step says how to start Docker Desktop and waits for it; there is no imitation fallback.

**`dojo validate`** proves each terminal step in a real container: setup runs, the checks must **fail** before the
learner does anything, the solution runs as the learner, and then every check must **pass**. The container is removed
either way. On a machine without Docker (CI), `dojo validate --no-docker` (or `DOJO_NO_DOCKER=1`) lints the steps and
skips the container part with a warning, not an error; without a running Docker it skips the same way.

**Azure machines (`"image": "azure"`).** Debian 13 slim with the real Azure CLI 2.93 and Bicep CLI 0.49.2, `jq`, `python3`,
`curl` and Azurite 3.38 (the official storage emulator; `dojo-azurite up` starts it, and `AZURITE_CONNECTION_STRING`,
`AZURITE_ACCOUNT_KEY` and `AZURITE_BLOB` are set everywhere). There is no subscription and no network: commands that need Azure
stop at `Please run 'az login'` after az has parsed them. Helpers for checks: `dojo-arm FILE.bicep` (the compiled resources as one
flat JSON array, modules included; `--template` for the whole template), `dojo-lint FILE.bicep` (bicep lint that fails on any
warning), `dojo-azparse SCRIPT` (does the real az accept each `az` line) and `kql` (a small interpreter of the KQL subset the
lessons teach, over sample workspace tables; not the Kusto engine). `tracks/azure` is the reference.

**`"azviz"` on a learn card** draws an Azure diagram (`ui/azviz.js`): `scopes`, `zones`, `token`, `dns`, `slots` or `planes`
(`{ "kind": "scopes", "assign": "rg" }`).
**PowerShell machines (`"image": "pwsh"`).** Debian 13 slim with PowerShell 7.6 LTS (the official package), Pester 6,
PSScriptAnalyzer 1.25, SecretManagement and SecretStore saved into the image, the offline help (`Get-Help -Examples` works),
`git`, `python3`, `jq`, `curl`, and `sshd` with the `powershell` subsystem (scenarios start it for remoting over SSH).
`tracks/powershell` is the reference. Its `dojo-step.json` says `"shell": "pwsh"`:

- the learner's terminal opens in **PowerShell**, through a line-based prompt (`netlabs/images/pwsh/dojo-repl.ps1`):
  multi-line input continues with `>> ` like the real host, `nano`/`vim`/`code FILE` open the page's editor, progress bars
  are hidden. Ctrl+C stops PowerShell and starts a fresh session (variables are lost, files stay); `exit` really exits;
- `solution` lines are **PowerShell**, and `dojo validate` runs them in `pwsh` one top-level statement at a time (a statement
  that throws reports its error and the next one still runs), like the learner typing them;
- `setup` and `checks` stay **bash** (call `pwsh -NoProfile -NonInteractive -c '...'` or `-File` from a check). A check that
  runs Pester should match the pass count with `expectContains`: `-WhatIf` messages and warnings go to stdout too.
- Windows-only cmdlets (services, CIM, the event log, scheduled tasks, the registry) are practised test-first: the module's
  Pester file defines an advanced-function stub when the command is missing (`function global:Get-WinEvent { [CmdletBinding()] param(...) }`)
  and mocks it with `-ModuleName`. See `tracks/powershell/08-windows-administration`.

A terminal step can be a **cold rebuild** like a code step: `"cold": true` with `"coldOf": "track/module/lesson#N"` pointing
at a terminal step borrows its `setup`, `checks`, `image`, `network` and `solution` (and its module's `files/`), and hides
hints and the solution. Write the cold step's own `prompt` restating the task without the commands.

### lab — link a lesson to a lab, and require it

Labs are where the visual and the hands-on live. A `lab` step puts one into the lesson flow and passes only when the
learner has done it there.

```json
{ "type": "lab", "lab": "composebuild", "challenge": "healthy",
  "title": "Build it: started is not ready", "prompt": "In the **Compose builder**, ...", "explain": "..." }

{ "type": "lab", "live": "13-pipes-and-plumbing", "task": "t3",
  "title": "Mission: pipes and plumbing", "prompt": "In the mission **Pipes and plumbing**, answer ...", "explain": "..." }
```

- **Visual labs** (`"lab"`): `netbuild`, `archbuild`, `composebuild`, `kubebuild`, `pipebuild`, `sysdesign`, `azurebuild`, `pki` or `vim`,
  and a `challenge` id from that lab's `CHALLENGES` list (in `ui/netsim.js`, `archsim.js`, `composesim.js`, `kubesim.js`,
  `pipesim.js`, `sdsim.js`, `azuresim.js`, `lab-pki.js`), or for `vim` a level id from `VIM_LEVELS` / `NANO_LEVELS` in `ui/vim-levels.js` (graded by real
  keystrokes on the emulator in `ui/vim-core.js`; replay each new level's `solution` through it in Node). The lab opens **inline** in the step, on that challenge (its full-screen button still works),
  and the step passes as soon as the lab's saved progress marks the challenge solved. Sandbox challenges (no XP) cannot
  be required.
- **Live labs** (`"live"`): a lab folder under `netlabs/labs` and a `task` id from its `lab.json` (or an array of
  ids). The step shows the task, opens the lab on its own page (with a **Back to the lesson** button that returns to
  this exact step), and passes when the lab has recorded the task as done. Live labs need Docker.
- Add lab steps **at the end** of a lesson: appending keeps every step index, which build pieces, drafts and `coldOf`
  references depend on.
- `dojo validate` checks that the lab, the challenge or the task exist (and that a challenge is not a sandbox).

### review — review a pull request

The learner sees a pull request (title, description, author, ticket, checks, files with unified or split diffs), comments on
lines or ranges with a category, picks a verdict and submits. The server grades it (`server/ReviewSteps.cs`, the only place the
grading lives) and the step then shows what a senior reviewer flags. Every review step is also listed in
**Labs → Code review practice**. `tracks/code-review/` is the reference content.

```json
{ "type": "review", "id": "free-shipping-threshold",          // unique slug across all tracks; progress is saved under it
  "title": "Review: free shipping", "prompt": ["What to look for, in a sentence or two."],
  "reviewer": "Ingrid Solberg",                                // optional name on the reveal cards
  "pr": { "number": 431, "title": "...", "author": "Priya Raman", "branch": "feature/x", "base": "main",
          "ticket": "PRC-398 ...", "checks": [ { "name": "build", "status": "pass" } ],   // pass | fail | pending | skipped
          "body": ["Markdown description."] },
  "files": [ { "path": "src/A.cs", "status": "modified",       // modified (default) | added | deleted | renamed (+ "oldPath")
               "lang": "csharp",                               // optional; guessed from the extension
               "diff": ["@@ -12,6 +12,7 @@ class A", " context", "-removed", "+added", " context"] } ],
  "issues": [ { "id": "off-by-one", "file": "src/A.cs",
                "match": "if (total > Threshold)",             // text that occurs in exactly one line of that side, or "line": 14
                "side": "new",                                 // new (default) | old (a removed line)
                "lines": 2,                                    // optional: the anchor covers this many lines; or "through": "text of the last line"
                "also": [ { "file": "tests/ATests.cs", "match": "..." } ],   // other places where the same finding counts
                "category": "bug",                             // bug | security | performance | design | tests | readability
                "accept": ["design"],                          // other categories that also count in full
                "severity": "blocking",                        // blocking | should-fix | nit
                "title": "Short name of the finding", "why": ["Markdown: what breaks, for whom, what instead."],
                "suggestion": ["    if (total >= Threshold)"] } ],        // optional replacement for the anchored new-side lines
  "fine": [ { "file": "src/A.cs", "match": "...", "why": ["Why this line is fine although it looks suspicious."] } ],
  "explain": ["Shown after a pass."] }
```

- **Diffs** are ordinary unified diffs, one string per line, without the `diff --git`/`---`/`+++` headers. Every line starts
  with a space, `+` or `-` (an empty string is an empty context line). The counts in `@@ -a,b +c,d @@` must match the lines
  below it and hunks may not overlap; `dojo validate` checks both. Keep a diff to roughly 30 to 150 changed lines.
- **An issue without `file`** is about the whole pull request (a missing test, a three-word description). It is found by a
  general comment (the box above the verdict) in its category.
- **Grading.** A comment finds an issue when it touches the anchored lines, or is within 2 rows of them in the same hunk;
  the wrong category still counts, for a little less. A comment on a `fine` line is answered with its `why`. That and any other comment
  that matches nothing is a false alarm: the first costs nothing, later ones a few points, and readability comments never cost anything. The step passes
  when the verdict fits and every blocking issue is found (without blockers: at least half of the should-fix weight).
- **The verdict is derived**: any blocking issue means Request changes; only should-fix issues accept Comment or Approve; only
  nits, or none, means Approve. Set `"verdict": ["comment"]` only to narrow that, and expect a validation error if it contradicts
  the severities.
- **A pull request that is fine**: `"clean": true` with `"issues": []`. Give it several `fine` spots on the lines a nervous
  reviewer would pick at.
- `dojo validate` checks that ids are unique, diffs parse, every anchor names exactly one existing line on its side, a `fine` spot
  does not overlap an issue, a suggestion sits on new-side lines, categories and severities are valid, there is an issue or
  `clean`, and that the reference review (a comment on every issue plus the derived verdict) passes with full marks.
- Write 2 to 6 issues and at least two `fine` spots. Distractors matter as much as the issues: a line that looks wrong and is
  not is what teaches a learner to trace before commenting. Never put anything shaped like a real credential in a diff; use
  values such as `example-password-not-real`.

**`"prdiff"` on a learn card** draws a small annotated diff with the same viewer, for showing a comment in place:

```json
"prdiff": { "title": "Three comments on one line",
  "files": [ { "path": "src/A.cs", "diff": ["@@ -22,3 +22,3 @@", " ...", "-old", "+new"] } ],
  "notes": [ { "file": "src/A.cs", "match": "new", "kind": "good",      // good | bad | info
               "label": "What, why, what instead", "author": "Ingrid Solberg",
               "category": "bug", "severity": "blocking", "text": "Markdown comment." } ] }
```

## Topics in the learning center

Every track is a topic card on the home page. `category` (e.g. "Programming", "Security") is shown above
the title, `icon` is a short string or emoji, and `order` sorts the cards. A topic does not have to be about
a programming language: set `"language": "csharp"` anyway when its exercises run C# (the certificates topic
does, to drive `System.Security.Cryptography`).

## Projects

A project is a module whose `module.json` has `"kind": "project"`. It appears under **Projects**
instead of on the lesson map. Its lesson files are **stages** of one growing program.

```json
{ "kind": "project", "title": "Tasks API", "summary": "...",
  "level": "After module 4.", "skills": ["Minimal APIs", "Validation"] }
```

Name the folder `pNN-name` (for example `p01-tasks-api`) and the stages `01-...json`, `02-...json`.
`tracks/csharp/p01-tasks-api/01-hello-http.json` is the reference stage.

A stage is an ordinary lesson: a briefing `learn` card, a few quick steps to teach what the stage
needs, and one to three `code` steps that grow the program. Two extra fields on a `code` step:

- `"carry": true` — the editor opens with the learner's own passing code from the previous code
  step of the project, not with `starter`. Still give a `starter`: it must be exactly the previous
  code step's `solution`, so the step is solvable on its own (and it is what a learner who jumps in
  gets). Every `solution` is the whole program so far.
- `"framework": "web"` — compile against ASP.NET Core and test over HTTP (below). `"web+efcore"` adds EF Core.

Write each prompt as a small spec: the endpoints or behaviour to add, with example requests and
responses. Say what must keep working. Later stages re-test earlier behaviour.

### Web steps (`"framework": "web"`)

The learner writes a real `Program.cs` with top-level statements that ends in `app.Run();`. The
dojo starts it on a private loopback port, waits until it listens, and calls
`DojoTests.Run(HttpClient http)` from your template against the live server:

```json
"template": [
  "{{CODE}}",
  "static class DojoTests",
  "{",
  "    public static async Task Run(HttpClient http)",
  "    {",
  "        var r = await http.GetAsync(\"/health\");",
  "        DojoWeb.Status(\"GET /health responds 200 OK\", 200, r);",
  "        Dojo.Eq(\"GET /health returns ok\", \"ok\", await DojoWeb.Text(r));",
  "    }",
  "}"
]
```

`{{CODE}}` comes first and `DojoTests` after it. The learner's own types (records, classes,
interfaces) go at the bottom of their code, after `app.Run();`, which is where C# requires them.

Helpers for web tests, on top of the `Dojo` ones:

| Call | Does |
|---|---|
| `DojoWeb.Status("name", 201, response)` | one row: the status code is 201 |
| `await DojoWeb.Text(response)` | the body as text |
| `await DojoWeb.Json(response)` | the body as a `JsonElement` (default if not JSON) |
| `DojoWeb.Prop(json, "title")` | a property as a string, case-insensitive, `null` if missing; numbers and booleans come back as raw JSON text (`"1"`, `"true"`) |

`http` has the base address set, so use relative URLs. Send JSON with
`http.PostAsJsonAsync("/tasks", new { title = "x" })`, `PutAsJsonAsync`, `DeleteAsync`, or a
`StringContent` when you need to send something malformed. Add headers per request with
`new HttpRequestMessage(HttpMethod.Get, "/tasks") { Headers = { { "X-Api-Key", "secret" } } }`.

Rules for web steps:

- Implicit usings add `Microsoft.AspNetCore.Builder`, `.Http`, `.Mvc`, `.Routing`,
  `Microsoft.Extensions.DependencyInjection`, `.Hosting`, `.Logging`, `System.Net`,
  `System.Net.Http`, `System.Net.Http.Json` and `System.Text.Json`.
- Only what ships in the ASP.NET Core shared framework is available: minimal APIs, DI, middleware,
  configuration, logging, `System.Text.Json`. No other NuGet packages (no Swagger), with one exception:
  `"framework": "web+efcore"` adds EF Core with SQLite (next section). Otherwise store data in memory.
- The server starts fresh for every check, so tests must create the data they rely on and must not
  assume ids beyond what the stage's spec promises (for example "the first task created gets id 1").
- One uncaught exception in `DojoTests.Run` ends the tests with a single failed row. Guard reads
  that can fail (use `DojoWeb.Prop`, which never throws) and wrap groups in `await Dojo.TryAsync`.
- Do not test timing. Do not rely on `DateTime.Now` values, only on their presence if needed.
- The Run button is hidden on steps with a template, so the prompt should tell the learner that
  **Run checks** starts the server and calls it.

### EF Core steps (`"framework": "efcore"`)

`"framework": "efcore"` compiles a step against EF Core and SQLite (`Microsoft.EntityFrameworkCore.Sqlite`,
the version the server ships with) and makes it run; `"web+efcore"` combines it with a web step. It applies
to `code` and `predict` steps. A track can set a default for all its C# steps in `track.json`
(`"framework": "efcore"`, as `tracks/efcore` does); a step's own `framework` wins, and "Try it" on learn-card
samples uses the track default.

- Extra implicit usings: `Microsoft.EntityFrameworkCore` (+ `.ChangeTracking`, `.Diagnostics`, `.Infrastructure`,
  `.Metadata.Builders`, `.Migrations`, `.Storage.ValueConversion`), `Microsoft.Data.Sqlite`,
  `System.ComponentModel.DataAnnotations` (+ `.Schema`), and for console steps `Microsoft.Extensions.Logging`
  and `Microsoft.Extensions.DependencyInjection`.
- Every run starts in a fresh, empty folder, so `UseSqlite("Data Source=library.db")` plus
  `Database.EnsureCreated()` always starts from an empty database. Steps with several `tests` reuse the folder
  between runs: call `EnsureDeleted()` first, or prefer one template run. For a database that lives only in
  memory, keep one open `SqliteConnection("Data Source=:memory:")` and pass it to `UseSqlite(connection)`.
- To show SQL deterministically, log only executed commands (plain `LogTo(Console.WriteLine)` includes
  timings): `.LogTo((id, level) => id == RelationalEventId.CommandExecuted, e => Console.WriteLine(((CommandExecutedEventData)e).Command.CommandText.ReplaceLineEndings(" ")))`.
  `ToQueryString()` shows one query without running it. Both are fine in `predict` answers.
- Methods called inside a query must not be local functions (expression trees cannot reference them); put
  them in a `static class`. SQLite stores `decimal` as text and cannot sort by it: use `int` cents or `double`.
- In web+efcore templates, tests can count the SQL commands a request runs by subscribing to the
  `Microsoft.EntityFrameworkCore` `DiagnosticListener` (see `tracks/efcore/p01-library-api`).
- EF Core programs JIT a large library and build a model before the first query (about 1 to 1.5 s of CPU),
  so their CPU limit is 8 seconds instead of 4.
- `dotnet ef` cannot run in a step; migrations can still be written by hand (with `[DbContext]` and
  `[Migration]` attributes) and applied with `Database.Migrate()`. Ignore
  `RelationalEventId.PendingModelChangesWarning` when there is no model snapshot.

### xUnit steps (`"framework": "xunit"`)

`"framework": "xunit"` compiles a C# step as a real **xUnit v3** test assembly (xUnit 4.0.3, the server's own NuGet
restore, `server/CodeDojo.csproj`), with **NSubstitute** 6, **Microsoft.Extensions.TimeProvider.Testing**
(`FakeTimeProvider`) and **Microsoft.AspNetCore.TestHost** (`TestServer`) available. `"xunit+web"` adds the ASP.NET Core
usings (tests host the app themselves with `builder.WebHost.UseTestServer()` and `app.GetTestClient()`; no port is
opened), `"xunit+efcore"` adds EF Core with SQLite. A track can make it the default in `track.json` (`tracks/testing` does).

- `using Xunit;` is implicit, as in a real v3 project. NSubstitute and the others need their own `using` lines
  (`using NSubstitute;`, `using Microsoft.Extensions.Time.Testing;`, `using Microsoft.AspNetCore.TestHost;`).
- Running the program runs xUnit's in-process console runner (`-parallelMode none -culture en-US`). Its real console
  output is shown under the results, and **every test (every `[InlineData]` row) is one results row**, named by its xUnit
  display name (`ShippingTests.Cost(total: 50, expected: 0)`). A failing row shows xUnit's message and the learner's lines.
- Top-level statements still win as the entry point, so ordinary `Dojo.*` template steps keep working in an xUnit track.
- Test classes must be `public`; `[Fact]` and `[Theory]` methods `public`. Async tests return `Task` (or `ValueTask`) and
  should pass `TestContext.Current.CancellationToken` to async calls (xUnit's analyzer warns otherwise in a real project).
- An xUnit run gets the larger CPU budget (8 s), like EF Core.

Three ways to grade with it:

1. **Hidden xUnit tests**: the learner writes code, the `template` holds `public class ...Tests` with `[Fact]`s after
   `{{CODE}}`. Each hidden test is a row.
2. **The learner writes the tests, checked against planted bugs** (the core of `tracks/testing`):

```json
{ "type": "code", "framework": "xunit",
  "xunit": {
    "target": ["public static class Shipping", "{", "    public static decimal Cost(decimal total) => total >= 50m ? 0m : 4.99m;", "}"],
    "minTests": 3,
    "mutants": [
      { "name": "the free-shipping boundary moved", "replace": [[">= 50m", "> 50m"]], "hint": "Test exactly 50." },
      { "name": "small orders ship free", "replace": [["0m : 4.99m", "0m : 0m"]] } ] },
  "starter": ["public class ShippingTests", "{", "}"],
  "solution": ["..."] }
```

   The learner's code is the test file; `target` is compiled beside it as `Target.cs` (show it in the prompt). The tests
   must pass on the target, number at least `minTests` (default 1; each `[InlineData]` row counts), and then **at least one
   test must fail on every mutant**: each mutant is the target with every `replace` pair applied once (each old text must
   occur), or a whole `"code"`, compiled with the same tests and run with `-stopOnFail`. A timeout or a crash also counts as
   caught, as in Stryker.NET. Rows: "xUnit finds at least N tests", "Your tests pass on the correct code", then one
   "Catches the bug: name" per mutant (with its `hint` when it survives). The output ends with a mutation report and score.
   `"file"` renames `Target.cs`. A step with a `target` ignores `template`; put helper types (interfaces, records) in the target.
   **Run** runs the learner's tests against the target.
3. **Test-driven**: `"xunit": { "minTests": 3 }` with no target. The learner writes the code *and* their own tests; the
   template's hidden test classes check the code, and the tests in classes the template does not declare must number at
   least `minTests`.

`dojo validate` checks the shape (`framework` includes `xunit`, `minTests` is a number, every mutant has a unique name
and its `replace` texts occur in the target), and runs the `solution` through the grader: it must pass on the target
and catch every mutant. Write mutants a good suite should catch (a boundary, a dropped rule, a wrong rounding, a skipped
call), never one no test can see (an equivalent mutant), and not ones that only rename things.

### gRPC and GraphQL steps (`"framework": "grpc"`, `"graphql"`)

`tracks/rpc` is the reference. The parts combine with the others: `"grpc"` (console), `"web+grpc"`, `"web+graphql"`,
`"web+grpc+graphql"`, `"xunit+web+grpc"`, `"xunit+graphql"`. They add grpc-dotnet 2.85 (server, client, reflection, health
checks, gRPC-Web, `Grpc.StatusProto`), `Microsoft.AspNetCore.Grpc.JsonTranscoding` 10.0 and Hot Chocolate 16.7 (server
`CSharpRunner.Rpc.cs`; restored like the OpenTelemetry libraries and copied to `rpclibs/`).

- **`"proto"`**: a step's `.proto` as lines (saved as `service.proto`) or `{ "name.proto": lines }` for several files. The
  real **protoc** and **grpc_csharp_plugin** from Grpc.Tools generate the messages, the `XxxBase` service classes and the
  clients before the learner's code is compiled, as `<Protobuf>` items do in a project. The well-known types and
  `google/api/annotations.proto` / `http.proto` are on the include path. protoc errors show on the `.proto`'s lines.
  `coldOf` copies `proto`. Show the `.proto` in the prompt: the learner cannot edit it.
- Implicit usings: `Grpc.Core`, `Grpc.Net.Client`, `Google.Protobuf` (not `Google.Protobuf.WellKnownTypes`: its `Enum` and
  `Type` clash with `System`); for GraphQL `HotChocolate`, `HotChocolate.Types`, `HotChocolate.Execution`, `GreenDonut`.
- **gRPC web steps run on real Kestrel over HTTP/2 without TLS**: the endpoint is HTTP/2 only and the tests' `HttpClient`
  speaks HTTP/2 (plain `GetAsync`/`PostAsJsonAsync` included). An `HttpRequestMessage` you build yourself defaults to
  HTTP/1.1: use `DojoGrpc.Request(method, url, content)`.
- Helpers: `DojoGrpc.Channel(http)` (a real `GrpcChannel` to the server under test), `await DojoGrpc.Status("name", StatusCode.NotFound, async () => ...)`,
  `await DojoGrpc.Fails(async () => ...)` (the `RpcException` or null); `await DojoGraphQL.Post(http, query, variables)` (a JSON
  POST to `/graphql`), `DojoGraphQL.At(json, "data.books.0.title")`, `.Count(json, path)`, `.Errors(json)`, `.Code(json, i)`.
- Tests run in the same process as the server, so they can read static counters in the learner's code (query counts for
  N+1 checks, attempts for retry checks). Always give client calls a deadline.
- The app runs as `Production`: Hot Chocolate refuses introspection (`HC0046`) and applies cost analysis (`HC0047`).
- xUnit steps host the app with `builder.WebHost.UseTestServer()` and call it with
  `GrpcChannel.ForAddress(server.BaseAddress, new GrpcChannelOptions { HttpHandler = server.CreateHandler() })`.

Terminal steps with `"image": "rpc"` get **buf** 1.75, **grpcurl** 1.9.4, `protoc` (from grpcio-tools) and **dojo-grpcd**,
a real gRPC catalog service (grpcio: reflection, `grpc.health.v1`, rich errors, deadlines; logs to `/var/log/dojo-grpcd.log`):
`dojo-grpcd start [--auth] [--no-reflection] [--search-ms N] [--unhealthy] [--ignore-deadline]` on `127.0.0.1:50051`. Its
contract is `/usr/local/share/proto/shop/catalog/v1/catalog.proto`.

**`"rpcviz"` on a learn card** (`ui/rpcviz.js`, run for real by `server/RpcViz.cs`; `dojo validate` runs each card):

| `kind` | Shows | Fields |
|---|---|---|
| `wire` | the protobuf bytes of a message (protoc + Google.Protobuf's `CodedOutputStream`), each tag, varint, length and payload coloured by field and decoded, bits on hover; the learner edits the JSON and the `.proto` | `proto`, `type`, `json`, optional `readAs: { proto, type, label }` (decode the same bytes with another schema version: unknown fields), `openProto`, `caption`, `title` |
| `timeline` | a real grpc-dotnet call (Kestrel HTTP/2 + GrpcChannel) as a sequence diagram from both sides; the learner switches modes and knobs | `mode` (`unary`, `server`, `client`, `bidi`), `messages`, `serverDelayMs`, `clientDelayMs`, `deadlineMs`, `cancelAfterMs`, `honorCancellation`, `failAt`, `failCode`, optional `expect` (the status validate requires, e.g. `DeadlineExceeded`) |
| `resolvers` | a real Hot Chocolate 16 execution over SQLite (authors, books, reviews): the resolver tree with timings and the SQL each resolver ran, naive (N+1) against DataLoader, with query counts | `query` (editable), `mode` (`naive` or `dataloader`) |

### Testing visuals (`"testviz"` on a learn card)

`ui/testviz.js` draws, under the card's text:

| `kind` | Shows | Fields |
|---|---|---|
| `pyramid` | the test pyramid and the testing trophy; each layer clickable (speed, count, catches, cost, tools) | `highlight`: `unit`, `integration`, `e2e` or `static` |
| `doubles` | a class under test with dummy, stub, spy, mock and fake around it; NSubstitute and Moq code for each | none |
| `mutation` | a Stryker-style report: the code with each mutant on its line, line coverage, the mutation score | `file`, `code` (lines), `mutants`: `[{ "line", "from", "to", "status": "killed\|survived\|timeout\|nocoverage", "by", "name", "hint" }]`, `covered` (line numbers), `lang` |
| `tdd` | a kata replayed step by step, with a red/green/refactor ring, the test list and the code | `title`, `steps`: `[{ "phase": "red\|green\|refactor", "list": ["[x] done", "[>] now", "[ ] later"], "code", "note" }]` |
| `flaky` | a grid of repeated runs (one row per test); flaky rows are marked; click a row for its cause | `title`, `subtitle`, `tests`: `[{ "name", "runs": "PPFP...", "cause" }]` (P pass, F fail, S skipped, same length) |

`dojo validate` checks each one (`server/TestViz.cs`): mutant lines exist and their `from` text is on that line, phases
are known, every flaky row has the same number of runs.

### Architecture visuals (`"archgraph"` and `"dddviz"` on a learn card)

`"archgraph"` draws the dependency graph of real C# code (`server/ArchViz.cs` compiles it with Roslyn, nothing runs;
`ui/archviz.js` draws it): one box per top-level type in a band per layer, one arrow per type it uses (base types,
attributes, fields, parameters, `new`, calls, extension methods), framework boxes (EF Core, ASP.NET Core,
DataAnnotations, ...), and rule violations in red with the line that caused them. The learner can edit the code and redraw.

```json
"archgraph": { "files": [{ "path": "Shop.Domain/Order.cs", "code": ["..."] }],      // or "code": [...] with "// File: X.cs" lines
               "layers": ["Web", "Infrastructure", "Application", "Domain"],        // default; a type's layer is the namespace segment
               "map": { "Shop.Sales": "Sales" },                                    // optional: namespace prefix -> layer (bounded contexts)
               "rules": { "Domain": [], "Application": ["Domain"] },                // allowed targets; "frameworks", "*" or a framework name
               "title": "...", "note": "Markdown", "focus": "Order", "expect": 3 }  // expect: number of violations, checked by validate
```
Without `rules` and `map` the Clean Architecture rule applies. `dojo validate` fails a card whose code does not compile
(`"allowErrors": true` allows it), whose types fall in no layer (`"allowOther": true`), or whose violation count differs from `expect`.

`"dddviz"` (`ui/dddviz.js`, checked by `DddViz` in `server/ArchViz.cs`) has four kinds: `contextmap` (`contexts` with `id`, `name`,
`type` core/supporting/generic/legacy/external, `items`, `note`, optional `at: [col, row]`; `relations` with `up`, `down`,
`upstream`/`downstream` patterns from OHS, PL, ACL, CF, a `kind` such as `customer-supplier`, and `flag` to mark a problem),
`eventstorm` (`columns` of stickies: actor, readmodel, command, aggregate, system, event, policy, hotspot; `"arrange": "events"`
lets the learner place the events in order and check), `aggregate` (`root`, `entities`, `values`, `refs` by id, `invariants`
with the fields they `touches`, `commands`, `events`) and `styles` (layered, hexagonal, onion, clean and vertical slices side by
side; `show`, `focus`). `tracks/architecture` uses them all.

### Commit graphs (`"gitgraph"` on a learn card)

`"gitgraph"` (`ui/gitgraph.js`, checked by `server/GitGraph.cs`) draws a commit graph the way a Git client does (lanes,
short hashes, subjects, authors, branch / remote / tag / HEAD labels) and steps through `frames`, so a card can show
the history before and after a rebase, cherry-pick, revert, reset or bisect.

```json
"gitgraph": {
  "commits": [ { "id": "a41f84d", "parents": [], "msg": "Subject", "author": "Aiko Tanaka" },     // oldest first; ids are 7-40 hex digits
               { "id": "862dbef", "parents": ["a41f84d"], "msg": "...", "from": "7177dd1" } ],     // "from": drawn as "new: copy of 7177dd1"
  "frames": [ { "title": "Before", "cmd": "git rebase main",          // cmd: a string or a list of lines, shown as the command that led here
                "refs": { "main": "a41f84d", "origin/main": "a41f84d" }, "tags": { "v1.5.0": "a41f84d" },
                "head": "main",                                       // a branch name, or a commit id for a detached HEAD
                "dangling": ["862dbef"],                              // commits no ref reaches: drawn as "no branch: reflog only"
                "marks": { "a41f84d": "good", "862dbef": "bad" },     // bisect: good | bad | test | skip; cleared commits are dimmed
                "reflog": ["862dbef HEAD@{1}: commit: ..."], "reflogTitle": "git reflog",
                "note": "Markdown under the graph" } ]
}
```
A frame shows the commits its refs, tags, `head` and `dangling` reach. `dojo validate` fails a card whose ids are not hex or
repeat, whose parents are not listed earlier, or whose frames name unknown commits. `tracks/git` modules 08 to 12 and `p02` use it.

The Git scenarios of modules 08 to 13 and `p02` share `files/lib.sh` (a copy per module: a step only sees its own module's
`files/`). It seeds the "parcel" repository with a fixed clock, teammates with example.com addresses, pull-request merges, a
bare `origin` under `/srv/git`, and `page_editor`, which makes `git rebase -i` and `git commit` open the page editor and wait.

### A module in another language

A `module.json` may set `"language"` (for example `"python"` in the C# topic `tracks/testing`): its code and predict
steps then run and are graded in that language (pytest steps included), and the editor highlights it. The track's
default `framework` is not applied to such a module.

## Tracks in Python, JavaScript or TypeScript

Set `"language"` in `track.json` to `"python"`, `"javascript"` or `"typescript"`. Code steps then run
in that language with the machine's own toolchain (Python 3, Node.js; TypeScript runs through Node,
which strips the types). The step format is the same as C#:

- `tests` with `stdin` / `expect` / `expectContains`, compared the same way.
- `require` / `forbid` regexes, tested with comments removed (string contents are NOT removed here).
- `template` with `{{CODE}}`, calling the same helpers, spelled for the language:

| | Python | JavaScript / TypeScript |
|---|---|---|
| equal | `Dojo.eq("name", expected, actual)` | `Dojo.eq('name', expected, actual)` (compared as JSON, so arrays and objects work) |
| condition | `Dojo.check("name", ok, "detail")` | `Dojo.check('name', ok, 'detail')` |
| raises | `Dojo.throws("name", ValueError, lambda: f())` | `Dojo.throws('name', () => f())`, `await Dojo.throwsAsync(...)` |
| printed text | `Dojo.capture(lambda: f())` | `Dojo.capture(() => f())` |

Put `{{CODE}}` first and the checks after it. `predict` steps run in the track's language too.

**TypeScript is type checked for real.** Before a TypeScript code step runs, **Check** runs `tsc --strict --noEmit`
(TypeScript 7, with `@types/node` 22, `--erasableSyntaxOnly`, `--moduleDetection force`; flags in `server/TsCheck.cs`) on
the template with the learner's code in it. A type error fails the step like a compile error, with the compiler's code
(`TS2322`) and the learner's line; an error in the template's lines shows as "the tests could not use your code". The
compiler installs itself with npm into `%USERPROFILE%\code-dojo\tools\tsc` the first time. Without it the step still runs
with a warning, except steps with `"typecheck": "required"` (steps that teach types), which then fail with a message.
Test types in a template with `// @ts-expect-error` inside a function that is never called: if that line compiles, tsc
reports `TS2578 Unused '@ts-expect-error'` and the step fails (see `typescript/05-typescript-types/04-generics`).

**Python graded by pytest.** A Python code step with `"pytest"` is run by real pytest
(`server/PyTest.cs`), in one of two ways:

```json
"pytest": { "module": "price.py", "tests": ["from price import total", "def test_total():", "    assert total(2) == 20"] }
```
Hidden tests: the learner's code is saved as `module` (default `solution.py`) and the `tests` file runs against it. Every
test, and every `parametrize` case, is one row named by its pytest id.

```json
"pytest": { "module": "slugify.py", "minTests": 4, "target": ["def slugify(title): ..."],
            "mutants": [{ "name": "upper case is kept", "replace": [["title.lower()", "title"]], "hint": "optional" }] }
```
The learner writes the tests: their code is a test file (`test_<module>`) for the correct `target`. It must pass there,
have at least `minTests` tests, and then fail on every mutant (the target with each `replace` applied, or a whole `code`).
Add `require` rules for `@pytest.mark.parametrize`, `pytest.raises`, `monkeypatch` or `tmp_path` when the step teaches
them. Optional `"files": { "data/x.csv": [...] }` adds files. Mutants must never write outside the run folder.
On Windows `Path` equality ignores case: compare `path.name` when case matters.

pytest comes from the dojo's tools environment (`%USERPROFILE%\code-dojo\tools\python`, a venv created on first use with
pytest and mypy), else the data science environment, else the system Python. Without pytest the step says how to install it.

**mypy.** `"mypy": true` on a Python code step also runs `mypy --strict` on the learner's code (as `solution.py`): one row
plus the errors on their lines. `"mypy": "required"` fails the step when mypy is not installed; `true` only warns.
The `--puzzles` alternative-answer search only runs for C#. The learner's line numbers in error
messages are correct; the one-line helper prelude is accounted for.

## The runtime

- Learner code is compiled as C# (latest) with nullable enabled, as a top-level-statements program.
- These usings are implicit: `System`, `System.Collections.Generic`, `System.IO`, `System.Linq`,
  `System.Text`, `System.Threading`, `System.Threading.Tasks`.
- Only the base class library is referenced. No NuGet packages (except EF Core for `"framework": "efcore"` steps, and
  xUnit v3, NSubstitute, FakeTimeProvider and TestHost for `"framework": "xunit"` steps).
- Culture is fixed to `en-US`, so number and date formatting is predictable.
- A run is stopped after 4 seconds of CPU time, or 15 seconds on the clock (the generous clock limit
  is deliberate: security scanners sometimes pause a new program for several seconds). Keep delays
  that actually elapse to 50 ms or less. When one side of a race is meant to lose and be abandoned
  or cancelled, make it long (2 seconds or more): it costs no time, and a thin margin such as 5 ms
  against 50 ms fails on a busy machine.
- Output must be deterministic: no `DateTime.Now`, no unseeded `Random`, no thread-order-dependent printing.
- Compiler errors report line numbers in the learner's own code, not the harness.

## Shape of a good lesson

- 8 to 12 steps, about 10 minutes. Never two `learn` cards in a row without an exercise between them.
- Mix the types: at least one drag-and-drop step (`order`, `blanks`, `match`, `sort`), at least one
  `predict` or `mcq`, and at least one `code` step. End on a `code` step that uses the whole lesson.
  In tool topics (Git, Linux, Docker, Kubernetes) the hands-on steps are `terminal` steps instead: real commands on a
  real machine, never a C# function that imitates the tool. A `lab` step may follow at the very end.
- Difficulty climbs inside the lesson: recognise, then complete, then write.
- A boss lesson is 3 to 5 `code` steps of rising difficulty that combine the module, with at most
  one short `learn` card to set the scene.
- Teach one idea per card, with a concrete example. Say why the feature exists, not only what it does.

### Learn it first: prerequisite lessons

A stage (or any lesson) may list the lessons that teach what it needs:

```json
{ "title": "Stage 5: Querying", "prereqs": ["csharp/06-generics-and-linq/03-linq-basics"], "steps": [ ... ] }
```

They show as chips above every step (a tick when already finished). Clicking one opens that lesson even
if it is still locked, with a banner and a Back to the project button that returns to the exact step the
learner left; their code is kept. Use full keys (track/module/lesson) that exist; 1 to 4 per stage.

### Blueprints

A project's `module.json` may carry a `blueprint`: the finished application's architecture. The Projects
page draws it in layers and lights each part up when the stage that builds it is finished.

```json
"blueprint": {
  "layers": ["Client", "Pipeline", "Endpoints", "Services", "Data"],
  "parts": [
    { "id": "list", "label": "GET /tasks", "layer": "Endpoints", "stage": 2, "note": "optional one-liner" }
  ],
  "flow": [["list", "store"]]
}
```

`stage` is 1-based. `flow` draws arrows between parts. A blueprint whose layers include `Endpoints` also
gets a "Run my code in the Workbench" button, which opens the learner's latest passing stage as a live app.

## Building a real artifact

Every topic can quietly assemble a real, usable artifact (a tool, a service, a script kit, a database) from the
learner's own passing code. The learner sees it as a dream on the topic page, watches its pieces light up as they
pass lessons, and finds it under **Builds** (`#/builds`), where they can open it as a Code space or download a
.zip. `tracks/git` is the reference: it builds **gitkit**, a .NET tool with real Git hooks. The full plan for every
topic is in `docs/CURRICULUM.md`.

### Declare the artifact in `track.json`

```json
"artifacts": [
  {
    "id": "gitkit",
    "title": "gitkit",
    "icon": "⎇",
    "kind": "dotnet-console",
    "pitch": "Your own Git sidekick: a command-line tool that refuses sloppy commit messages ...",
    "summary": "One line for lists.",
    "features": ["`gitkit lint-msg`: a commit-msg hook that enforces the 50/72 rules", "..."],
    "preview": { "type": "terminal", "frames": [ { "cmd": "gitkit hash-object README.md", "out": ["ce0136..."] } ] },
    "run": "dotnet run -- help",
    "template": {
      "gitkit.csproj": ["<Project Sdk=\"Microsoft.NET.Sdk\">", "..."],
      "Program.cs": ["return GitKit.Kit.Run(args);"],
      "Lint.cs": ["// a stub until the learner writes it", "..."]
    }
  }
]
```

| Field | Meaning |
|---|---|
| `id` | Unique across all tracks; 1-40 letters, digits, `-` or `_`, starting with a letter. Also the Code space name. |
| `kind` | `dotnet-console`, `dotnet-web`, `python`, `node`, `shell`, `sql`, `docs` or `infra`. Picks the kind of Code space it opens as (`shell`, `sql`, `docs`, `infra` open as plain folders). |
| `pitch`, `features`, `preview` | The dream reveal: shown big on the topic page and before the topic's first lesson, then as a compact header. `preview` may hold `frames` (a terminal session typed out), `demo` (Markdown, usually a fenced code block) and/or `image` (a path under the track folder, e.g. `assets/kit.png`; .png .jpg .gif .webp .svg). |
| `run` | How to run the finished thing; shown on the Builds page. |
| `template` | Every file that is not a lesson piece: project files, the host program, README, and a **stub for every piece** so the artifact builds and runs at every stage. Each value is a string or an array of lines. Paths are relative, use `/`, and may not use `..`, `.git` or absolute paths. |

### Mark the pieces on code steps

Any code step, in any language (C#, Python, TypeScript, SQL), can add a piece:

```json
{ "type": "code", "title": "A commit message linter", ...,
  "build": { "artifact": "gitkit", "file": "Lint.cs", "title": "Commit message linter",
             "unlocks": "gitkit lint-msg now refuses sloppy commit messages.",
             "transform": ["namespace GitKit;", "", "public static partial class Kit", "{", "    {{CODE}}", "}"] } }
```

- When the learner passes the step, their code (after `transform`) is saved as the newest version of `file`.
  Revealing the solution does not count.
- `transform` (optional) wraps the code into a real file: `{{CODE}}` marks where it goes, and when `{{CODE}}` is
  indented every line of the code gets that indent. Use it to put a learner's top-level methods into a class.
- `mode`: `replace` (default) or `append` (adds to what the template and earlier pieces left in the file).
- `stub` (optional): what the file holds until the piece is earned, when the template does not have the file.
- `unlocks` (optional): one line for the "piece added" toast.
- **Pieces grow by replacement.** Several lessons may build the same file with `replace`; pieces apply in teaching
  order (lesson key, then step), so a later lesson's version replaces an earlier one. That is intended. `dojo
  validate` only warns when two steps of the *same* lesson replace the same file, or when a `replace` wipes what
  earlier steps appended.
- The template's stub and the learner's piece must expose the same names, so the host compiles either way. In
  gitkit, `Kit.cs` calls `Lint(...)`; the stub throws "not built yet, pass lesson X" and the piece does the work.

### Dreams: let the learner choose

Instead of one fixed artifact, a track may offer 4 to 5 **dreams**: themes over one shared skeleton. The learner
picks one on the topic page (the profile from the welcome questions suggests one) and can change it later; every
dream keeps its own pieces, and pieces carry over to the new dream when its skeleton has the same file.

```json
"dreams": [
  { "id": "sidekick", "title": "Sidekick", "icon": "◆", "pitch": "...", "tags": ["productivity", "web"],
    "needs": ["docker"], "preview": { ... }, "lexicon": { "App": "Sidekick", "item": "task" },
    "artifact": { "kind": "dotnet-web", "template": { ... }, "run": "dotnet run --project src/sk" } }
]
```

- The first dream is the flagship and the default. The dream's `id` is its artifact id.
- **Coming soon**: `{ "id": "pantry", "title": "Pantry", "icon": "◇", "pitch": "...", "soon": true }` announces a
  dream that is not built yet. The picker shows it greyed out with "Coming soon"; it needs no `artifact`, is never
  suggested or chosen, and `dojo validate` skips it. A track with one real dream plus coming-soon ones does not get
  the "declare 4 or 5" warning.
- `tags` match the interests in the learner's profile; `needs: ["docker"]` lowers it for Windows-only learners.
- A build marker for the chosen dream says `"artifact": "@dream"` (or leaves `artifact` out).
- **Lexicon**: `{{key}}` in a step's title, prompt, starter, solution, template, tests, explain, hints, a learn
  card's body and `build.file` / `build.title` is replaced from the chosen dream's `lexicon`. `{{CODE}}` and unknown
  keys are left alone.
- **Variants**: when wording is not enough, a step carries `"variants": { "<dreamId>": { ... } }`. A variant
  overrides any of `prompt`, `starter`, `solution`, `tests`, `template`, `require`, `forbid`, `hints`, `explain`,
  `title`, and the piece's `file`, `transform`, `stub`, `unlocks` (or a nested `"build": { ... }`). The server
  serves and grades the version for the learner's dream, so tests always match the prompt shown.
- `dojo validate` checks every step once per dream, so every variant's reference solution must pass.

### What `dojo validate` checks

Artifact and dream ids are valid and unique, `kind` is known, template paths are safe and values are text,
preview images exist in the track folder, every marker names a declared artifact (or a dream track for `@dream`),
marker files are safe paths, variants name real dreams, and each reference solution passes for every dream.
It warns when an artifact has no pitch, no `run`, or no lesson that builds it.

### Export

"Open as a Code space" writes the template plus the learner's pieces into a space named after the artifact. The
space remembers the hash of every file it wrote. A file the learner has edited in the space since is never
overwritten: the new version is written beside it as `name.dojo-new`. "Download as .zip" gives the same files.

## Pacing: prove it, keep it

Learners must not rush through. Four fields make them prove a skill, come back to it, and see their earlier work
reused (the plan is `docs/CURRICULUM.md` 1.2 and 3.4-3.5; the engine is `server/Pacing.cs` and `ui/pacing.js`).
Every field is optional: a track without them behaves exactly as before.

### `uses`: call the learner's earlier pieces

A code step lists earlier pieces its code depends on, either inside its `build` or on the step itself (a review
step that builds nothing):

```json
{ "type": "code", "title": "Weekly report", "...": "...",
  "template": ["{{CODE}}", "Dojo.Eq(\"Report\", \"2h 05m\", Report(entries));"],
  "build": { "file": "src/Sidekick.Core/Report.cs", "uses": ["src/Sidekick.Core/Duration.cs"] } }
```

| Entry | Means |
|---|---|
| `"src/Core/Journal.cs"` | that file of the artifact this step builds (its `build.artifact`, else the learner's dream, else the track's only artifact) |
| `"gitkit:Lint.cs"` | that file of artifact `gitkit` in this track |
| `"csharp/sidekick:src/X.cs"` | that file of artifact `sidekick` in track `csharp` |
| `"csharp/@dream:src/X.cs"` | that file of whichever dream the learner builds in `csharp` |

- Lexicon tokens work in entries (`"src/{{App}}.Core/Duration.cs"`).
- When the step is checked, the learner's **current** version of each file (template, stub, then their pieces, each
  wrapped by its own step's `transform`, as the artifact assembles them) is compiled with their code: C# as an extra
  source file, Python as a module beside `main.py` (on `sys.path`), JavaScript/TypeScript as a sibling file at the
  same relative path, SQL run after the step's `setup`.
- **C#: the step's own code is wrapped too.** A C# step with `uses` and a `build.transform` is compiled the way the
  artifact compiles: the learner's code goes inside its own transform as a separate file (so members of one
  `static partial class Game` from several pieces meet), and the `template` becomes only the harness. Its
  `{{CODE}}` is left empty, so the checks call **through the wrapper**: with
  `"transform": ["namespace Delve;", "public static partial class Game", "{", "    {{CODE}}", "}"]` the template
  says `Dojo.Eq("Potion(5)", 25, Delve.Game.Potion(5));` (Sidekick: `Sidekick.Sk.Format(...)`). Members therefore
  need an access level the harness can reach (`public static` or `internal static`). The learner's code can call
  the earlier members directly (`Heal(hp)`), exactly as in the finished artifact. Compiler errors keep the learner's
  own line numbers. Add `"wrap": false` to the step to put the code at `{{CODE}}` as usual instead (then the template
  must reach the pieces by their full names).
- **`uses` replaces given copies.** Before `uses` existed, steps pasted a reference copy of earlier pieces into their
  `template` or `starter` as given code. With `uses`, delete those copies: the engine supplies the piece (the
  learner's or the reference one), and a second copy is a duplicate definition that does not compile (`dojo
  validate` reports it as "reference solution does not pass").
- A piece the learner has not earned (or only has in an older version than the one this step expects) is replaced
  by the **reference** version: the `solution` of the step that builds it, after that step's `transform`. The
  results say so ("Using the reference version of Duration.cs").
- If the learner's own piece is broken, the review fails. That is the point: fix the earlier piece.
- Rules (`dojo validate`): every entry must be built by a step **earlier in teaching order** (lesson key, then
  step), never the step's own `build.file`, and the reference solution must pass with the reference pieces.
  Pieces must compile together with the step: no top-level statements in a used C# piece, unique type names.

### `cold`: rebuild it from memory

```json
{ "type": "code", "title": "Cold rebuild: Duration.Format", "cold": true, "timeLimit": 300,
  "prompt": "Write `static string Format(int seconds)` again, from memory.", "solution": "...", "template": ["..."] }
```

- `"cold": true` on a code step (or on the lesson object, for every code step in it): the editor starts empty
  (`starter` and `carry` are ignored), hints and "Show solution" are hidden, autocomplete is off, the step cannot be
  skipped and no draft is kept. The server strips `starter`, `hints` and `solution` before the page gets the lesson;
  grading uses the full step. The UI frames it as "Cold rebuild: from memory".
- `"timeLimit"` (seconds, 10-3600, cold steps only): a gentle timer. Going over never fails the step; it counts as one
  mistake for the lesson's stars.
- `"coldOf": "csharp/02-methods/04-duration#6"` (step number counting from 1): the cold step borrows `tests`,
  `template`, `require`, `forbid`, `setup`, `check`, `stateQuery`, `framework`, `stdin`, `solution`, `uses`,
  `prompt` and `title` from that step, so the two never drift apart. Fields written on the cold step win. A
  `coldOf` step is cold automatically; passing it marks the original piece as proven from memory. It does not
  rebuild the piece (it has no `build`).
- Put one short cold step (one piece) in each module, just before the boss. Leave `hints` out: they are hidden anyway.

### `gate` in `module.json`: prove it to unlock the next module

```json
{ "title": "Methods and collections",
  "gate": { "requires": ["boss"], "minStars": 2, "cold": ["055-cold-rebuild"] } }
```

| Field | Meaning |
|---|---|
| `requires` | `"boss"` (every boss lesson of this module), lesson ids of this module, or full `"track/module/lesson"` keys. Each must be finished with at least `minStars`. |
| `minStars` | 1-3, default 1. Learners whose profile says "build things for myself" get 1 (relaxed); the cold check still counts. |
| `cold` | Lesson ids (or `"lesson#N"` for one step) whose cold steps must be passed. A lesson with no cold step counts when finished (and `dojo validate` warns). |
| `boss` | Older form: `"boss": { "minStars": 2 }` means `"requires": ["boss"], "minStars": 2`. |

- Until a module's gate is proven, **every later module** on the map stays locked (lessons already finished stay
  open). The map shows a gate card after the module: "Prove it to unlock Module 4", what is still needed, links.
- Free roam (Profile) still opens everything; the gate card then says "not yet proven".
- **Spaced re-proof**: when a gate is first proven, the module's first cold step (from `gate.cold`, else any cold step
  in the module) comes back in Practice after 3 and 10 days as "Can you still do it?". Passing within three runs
  keeps it proven; "I cannot remember it yet" or failing marks the module **rusty** (amber on the map) until a
  re-proof passes. Nothing is locked by rust.
- **Rush detector** (no field): a lesson finished in under 35% of its `minutes` while using at least
  max(2, exercises / 4) hints and answer reveals gets a kind nudge on the summary ("You moved fast: try the cold
  rebuild?"), earns no quest progress, and queues the module's cold step for tomorrow. It never blocks. So give
  every lesson an honest `minutes`.

### What `dojo validate` checks for pacing

`uses` entries resolve to a piece built earlier and the reference solution passes with the reference pieces;
`cold`, `timeLimit` and `coldOf` sit on code (or terminal) steps, `timeLimit` is 10-3600 and `coldOf` points at a step of the same type; a cold
step with hints is a warning; every gate's lessons exist, a gate that asks for the boss has one, `minStars` is 1-3,
and its `cold` lessons have a cold step.

### The learner profile file

The welcome answers are kept in `.state/profile.json` (`GET`/`PUT /api/profile`) as well as in the progress file
(`state.profile`, the cache). The newer of the two wins on load. Reordering "Your path" on the home page (Reorder,
then drag or the arrows) saves `path` to the profile.

## Flashcards, katas and error explanations

### Flashcards: made from your lessons

Practice → **Flashcards** reviews cards from every lesson the learner has finished, scheduled with SM-2 spaced
repetition (Again / Hard / Good / Easy; `ui/srs.js`). Most cards are made automatically (`server/Flashcards.cs`), so
good content gives good cards:

- every **senior's toolkit** entry: "What does `cmd` do?" (its `what` and `when`), the reverse "You need to: ...
  Which command?" (shell commands, `lang` bash or powershell, can be **typed** from memory and are compared token by
  token, flags in any order), and one card per entry in `flags`;
- **glossary-style definitions** in learn cards: a line `- **Term**: definition` or a sentence `A **term** is ...`
  (not inside code blocks or tables). Write definitions this way when a term is worth remembering;
- every `match` pair, with the step's prompt as context.

Hand-written cards go in the lesson file, next to `steps`:

```json
"cards": [
  { "front": "Undo the last commit but keep its changes staged?", "back": "git reset --soft HEAD~1", "type": "command" },
  { "front": "Why is `SELECT *` risky in a view?", "back": ["Columns added later change its shape;", "list the columns."] }
]
```

`front` and `back` are Markdown (a string or an array of lines). `"type": "command"` lets the learner type the answer
(one command on one line). Optional `context` (shown above the front) and `lang` (highlighting). `dojo validate`
checks the fields, the lengths (front 600, back 1200 characters) and that no two cards share a front.

### Katas: `content/katas/<id>.json`

Short timed exercises on the **Katas** page (`#/katas`), one picked per day. A kata is a code step with a few more
fields; the format is at the top of `server/Katas.cs` and `content/katas/cs-parse-log-line.json` is the reference.
`title`, `summary`, `language` (`csharp`, `python`, `typescript`, `sql`), `difficulty` (`easy`, `medium`, `hard`),
`minutes` (5-15), `tags`, `prompt`, `starter`, `solution`, `hints`, the grading fields of a code step (`template`,
`tests`, `require`/`forbid`, `pytest`; SQL: `setup`, `check`, `stateQuery`), and `wrong`: plausible broken solutions
that the hidden tests must reject. File names start with the language (`cs-`, `py-`, `ts-`, `sql-`).

`dojo validate katas` (or `katas/<id>`) proves each one: the reference passes, the starter fails, every `wrong`
answer fails, and it warns below 3 check rows. The learner never receives the solution, template, tests or wrong
answers; checks run on the server.

### Interview problems: code steps with `"problem"`

`tracks/interview` is written as ordinary lessons whose problem steps carry a `"problem"` object (format at the top of
`server/Interview.cs`): `id`, `summary`, `difficulty`, `minutes` (10-45), `pattern`, `complexity` (`time`, `space`, `why`),
`naive` (a correct but too slow solution), `wrong` (plausible bugs) and `trace` (`call` + the solution + `types`, with a
`view`). Each one is also a kata, `iv-<id>`, under the **Interview** filter of the Katas page (timer, personal best,
history, retries), and the mock interview (`#/katas/mock`) picks two of them. After solving, the step shows the reference
solution, its complexity and its trace.

Performance tests use `Dojo.Fast("label", 1500, () => F(big))`: it runs the call on its own thread with a large stack, adds
a row "Performance: label", and ends the run as soon as the time is up. Put it after the correctness rows, and put any
other check that a slow solution cannot finish **after** it. `dojo validate` proves that the reference passes, the
starter fails, the naive solution fails on a Performance row (and passes the rest, or it warns), every wrong answer
fails, and the trace runs. Name edge-case rows "Edge case: ..." (the mock interview rubric counts them).

### Explain this error: `content/errors/*.json`

Any failed run or check that holds a compiler or runtime error gets an **Explain this error** button. The entry is
picked by compiler code (`CS0165`, `TS2322`), by exception type (`KeyNotFoundException`, `KeyError`, `TypeError`),
narrowed by a `message` regex, or for SQLite by the message alone. The format is at the top of `server/ErrorKb.cs`;
every entry needs `title`, `explain`, `causes`, `fix`, `before`, `after`, and a `specific` sentence with `{name}`
groups from `message`/`capture` (`{onLine}` adds " on line N"). `hunt` finds the likely line when an exception
arrives without one. `dojo validate errors/` lints the whole knowledge base.

With an Anthropic API key saved in Profile → Settings (kept in the state folder as `tutor.json`, never sent to the
browser), the button can also ask the tutor (`server/Tutor.cs`), which explains and hints but never writes the
solution of a graded step.
