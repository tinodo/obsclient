# Contributing to OBSClient

Thanks for your interest in improving OBSClient, a .NET client for OBS Studio's
[obs-websocket](https://github.com/obsproject/obs-websocket) protocol!

## Before you start

- Everyone who takes part in this project is asked to follow the [Code of Conduct](CODE_OF_CONDUCT.md). It also says how to report
  behavior that breaks it.
- For bugs or feature requests, please open an issue first using the provided templates so we can discuss the
  approach before you invest time in a PR.
- Check [obs-websocket's protocol docs](https://github.com/obsproject/obs-websocket/blob/master/docs/generated/protocol.md)
  for the authoritative definition of requests, events and enums. OBSClient aims to track the latest obs-websocket
  protocol version.

## Development setup

- .NET SDK 10.0 (the library targets `net10.0`; see `OBSClient/OBSClient.csproj`).
- `dotnet test OBSClient.Tests/OBSClient.Tests.csproj` restores and builds the library and runs the tests. It works on
  Windows, Linux and macOS, and is what CI runs on each of them.
- CI also measures what the tests reach of the library (`--collect:"XPlat Code Coverage"`), and `tools/coverage_summary.py` puts it in the
  summary of the Linux run: the lines and the branches of the hand-written code, the generated code under `OBSClient/Generated` on its own, and
  the files with the most lines that no test reaches. The same step fails when the hand-written code is reached for less than the floor in
  `tools/coverage-floor.json`, so a change that takes tests away, or adds code that has none, does not go unnoticed. Raise the floor when the
  coverage has gone up (keep a margin of about two points: a few tests only run on one system); lower it only when code that was reached is
  gone on purpose, and say why in the pull request. Locally, `dotnet test OBSClient.Tests/OBSClient.Tests.csproj --collect:"XPlat Code Coverage"
  --results-directory ./TestResults`, then `python tools/coverage_summary.py "TestResults/**/coverage.cobertura.xml" --floor tools/coverage-floor.json`
  (the number of another system differs a little from the one of Linux, which is the one that the floor is for).
- `dotnet build OBSClient.sln` builds everything, including the WinUI 3 test app (`OBSClient.TestApp`, see below), so it needs
  Windows and the .NET 10 SDK; on Linux and macOS it fails with NETSDK1100. CI builds the test app on its own Windows job.
- `samples/ConsoleSample` is a small program that uses the library (`dotnet run --project samples/ConsoleSample`, with OBS Studio running).
  CI also builds it against the package that was just packed, for both target frameworks, the way a consumer of the package does: that is
  what shows that the package can be used.
- The icon of the package, `OBSClient/icon.png`, is drawn by `python tools/make-icon.py` (it needs Pillow) from the same drawing as the logo of
  the site, `docs/images/logo.svg`: change them together. `tools/verify-package.py` checks that the package has it, and that it is a PNG that
  nuget.org accepts: a whole file (the checksums of its chunks, chunks in the order, the number and the size that PNG asks for, a valid header, palette
  and transparency, and image data that is as long as its header says, row by row), of at most 1 MB and at least 128 by 128 pixels. It has to be
  a plain image: besides the chunks that every PNG has it may only have `tRNS`, `sRGB`, `gAMA` and `pHYs`, and no metadata (text, colour profiles,
  times, ...), so save it without metadata; `tools/make-icon.py` writes none. The pixels are not decoded: look at the icon when you change it.
- The license of the package is the SPDX expression `MIT` (`PackageLicenseExpression` in `OBSClient/OBSClient.csproj`), which is what nuget.org and
  license scanners read; NuGet does not allow a license file next to an expression as the license, so the `LICENSE` file is packed as a plain
  file (the license asks for its notice to be included with copies) and not named as the license. `tools/verify-package.py` checks both: the
  expression in the nuspec, and the file in the package. The copyright line of the package is the one of `LICENSE`, and its release notes are the
  GitHub release of its version (`v` and the `<Version>`).
- The README is also the page of the package on nuget.org, which renders it with Markdig and with less than GitHub does: it drops a relative link
  (the page shows the text without a target) and shows raw HTML as text. So the README uses absolute links
  (`https://github.com/tinodo/obsclient/blob/main/CONTRIBUTING.md`) and Markdown only (`**bold**`, not `<b>`), and its images come from a domain
  that nuget.org renders images from (`img.shields.io`, the badge of a GitHub workflow, ...: the list is in the documentation of nuget.org, "Allowed
  domains for images and badges", and the one in `ReadmeTests`; the badge of the Scorecard is drawn by shields.io for that reason, and not by
  `api.scorecard.dev`). `ReadmeTests` parse it with Markdig as well, in the version that nuget.org runs (see *Dependency updates*), so the parser
  decides what is a link, what is HTML and what is code, and
  fail on a relative link or image, a link without a target, raw HTML and an image from another domain; `tools/verify-package.py` checks that the
  package has the README. A published version cannot be changed, so a mistake in the README stays on nuget.org until the next version.

The test suite runs against an in-process fake obs-websocket server (`OBSClient.Tests/TestSupport`), so you do not
need a running copy of OBS Studio to run or write most tests.

**Property-based and fuzz tests** (`OBSClient.Tests/Fuzz`) use [FsCheck](https://fscheck.github.io/FsCheck/): where an example says that
something works, a property says what has to be true of *all* input, and a generator brings the input. `PropertyTests` hold properties of
plain functions (the converters, the conversion of levels to decibels, the references to scenes and inputs); a failure prints the case and
the seed. `ReceiveFuzzTests` connect a client to the fake server and send it what a server could send but should not (`FrameGenerators`:
members of the protocol with the wrong type or missing, JSON of other shapes, text that is not JSON, messages that are cut off, responses
and events with their documented fields wrong), and check after each that the client is still connected and answers the next request, and
that a response that cannot be read fails its own call at once. They run from a fixed seed, 300 cases each, so a run is the same every
time. To look further: `OBS_FUZZ_CASES=20000 OBS_FUZZ_SEED=7 dotnet test OBSClient.Tests --filter Category=Fuzz` (with `--logger
"console;verbosity=detailed"` it says how many of the responses were read, and how many events were raised). When a campaign finds
something, keep the case as an example next to the fix (`ServerMisbehaviourTests`, `PropertyTests`): a fixed seed does not repeat it for ever.
Hello and Identified frames are left out on purpose: a server does not send them after the handshake, and the client ends the connection
for one that is broken.

### Keeping up with obs-websocket

Most of the client is generated from obs-websocket's own protocol definition, so that it cannot drift from the protocol:

| Input (under `tools/protocol`) | What it is |
| --- | --- |
| `obs-websocket-protocol.json` | A copy of obs-websocket's `docs/generated/protocol.json`. |
| `overlay.toml` | The decisions that the definition cannot make for the client: the names of response and event types, the C# type of a field (the protocol only says `String`, `Number`, `Object`, ...), nullability, patches where upstream's documentation does not match what obs-websocket does (checked in its source), the ordinals of the `RequestType` and `EventType` members, and the few requests that are written by hand. |
| `generate.py` | Writes the C# under `OBSClient/Generated` (the method of `ObsClient` and the builder of `RequestBatchMessage` for each request, the response and event types, the registries and the two enums), `OBSClient.TestApp/Generated/ProtocolCatalog.g.cs` (every request and event as data, with the code that sends or observes it, for the test app) and `OBSClient.Tests/Protocol/protocol.schema.json`, the snapshot the tests compare with. |

The generated files are committed and compiled into `OBSClient.dll`; **do not edit them**, change the inputs and run
`python tools/protocol/generate.py` (Python 3.11 or later, standard library only). CI runs it with `--check` and fails when a
generated file is not what the generator produces, and runs the tests of the conventions it follows
(`python -m unittest discover -s tools/protocol -p "test_*.py"`). The definition, the overlay and the generator are inputs of the build: none
of them is part of the NuGet package, which stays a single assembly (`tools/verify-package.py` and `PackagingTests` check that).

The tests in `OBSClient.Tests/Conformance` call every request method of `ObsClient` and every batch builder of
`RequestBatchMessage` (an object that is identified by name and by UUID is tried both ways), check that each sends the request it
is named after and compare what is sent with the snapshot, answer each request with the response the snapshot documents for it, and
send every event the way the snapshot documents it. A missing request, a field that cannot be sent, a mistyped field name, a wrongly
registered response, a method wired to another request, or a response or event the client cannot read fails the build; that
includes the parts that are written by hand. `ProtocolShapeTests` also checks that every member of a request, a response and an
event holds the kind of value that the protocol documents (string, number, boolean, object or array), and that an argument can be
left out (the parameter accepts null and has a default value) exactly when the protocol says that its field is optional. A difference
on purpose (a null that deletes a value, a parameter that stands for several fields, a method that is written by hand) is a decision in
that class: it names the one difference that it allows for a parameter, with its reason, and a test fails when it is not needed any more.

When obs-websocket publishes a new version (a scheduled workflow opens an issue when it does, and tries the update):

1. `python tools/protocol/update.py --latest` fetches the definition, records the version, runs the generator and lists the differences.
   (`--dry-run` only reports; `--tag 5.8.0` picks a version.)
2. Build and run the tests. A new request, event or field is already in the client. What the generator cannot decide, it says
   (it stops with the line to add to `overlay.toml`: for example the C# type of a new kind of field, or a reference type for a
   new pair of `<x>Name` and `<x>Uuid` fields), and what it has to leave to you fails a test. So does a new request or event that the model (`ObsModel`)
   does not cover: `ModelCompletenessTests` says which, and it is covered in the model, or listed in that test with the reason that the model needs nothing for it.
3. Commit the result, together with a line in the CHANGELOG.

How the methods follow from the definition (see `Model.request_params` in `protocol_model.py`): an `<x>Name` field and an `<x>Uuid` field
are one parameter `<x>` of a `SceneRef`, `InputRef` or `SourceRef`; `canvasUuid` is the last parameter; a field that is optional is
`T? x = null` and is left out of the request when null; a response with one field is returned as that value and one with
several as its type. A request that the client offers in another shape (`TriggerHotkeyByKeySequence`, `Sleep`) is listed under
`[manual]` in the overlay and written by hand in `ObsClient_ManualRequests.cs` and `RequestBatchMessage_ManualRequests.cs` (and
given a descriptor for the test app in `OBSClient.TestApp/Catalog/ManualCatalog.cs`; the generator checks that);
convenience methods that are not requests of the protocol (`SetInputVolumeDb`, the projector shortcuts) are in `ObsClient_Shortcuts.cs`.

One rule that is easy to forget: the numeric values of the public enums are embedded in assemblies that use them. The generator
keeps the values of the members of `EventType` and `RequestType` (they are listed in `overlay.toml`; a new member gets the next
number) and `EnumStabilityTests` guards them; when you add a member to another public enum by hand, add it **at the end**.

### The test app

`OBSClient.TestApp` is a WinUI 3 application (Fluent 2: Mica, a navigation pane, theme colors, the type ramp of Windows 11) whose
only purpose is to **try every request and event of the library by hand against a real OBS Studio**. It replaces the old WinForms
sample, and it is not part of the NuGet package.

| Page | What it does |
| --- | --- |
| Connection | Host, port, password and the events to receive (a Reidentify applies a change while connected). Shows the version of OBS Studio and the traffic of the session. |
| Explorer | Every request of the protocol (and the hand-written ones and the shortcuts), grouped like the protocol documentation, with an editor per parameter that suits its type (scenes and inputs are offered from OBS Studio, by name or by UUID). The result is shown three ways: as the client returned it, as OBS Studio sent it, and a **comparison** of the two that lists what OBS Studio sent and the client does not return (a nested member the client does not know, for example), what the client returns and OBS Studio did not send, and members that are another kind of value. A request can also be put in the batch (Ctrl+Enter sends it). |
| Batch | The requests that were put in the batch from the Explorer, in the order they will run (move, remove). Choose how OBS Studio runs them (serial in real time, serial per frame, parallel) and whether it stops at the first failure, send the batch, and see the response of each request the same three ways: as the client returned it, as OBS Studio sent it, and compared. |
| Events | Every event as the client raises it, with the raw message of OBS Studio next to it. |
| Log | Every message that went over the wire (the client logs them at the debug level) and everything else the client reports; export as JSON lines, and export the **observed shapes**: for each response and event, which members were seen and what kind of value each was. |

What it shows is a sample: a member that was not seen may exist, and a hardware dependent feature (the virtual camera, the replay
buffer, a streaming service) only answers when OBS Studio has it. Exports go to `Documents\OBSClient Test App`; passwords and stream
keys are hidden in them unless you say otherwise, but check a file before you share it. The log keeps every message whole, a screenshot
included (up to 40 million characters; the oldest entries go first): the screen leaves a very long string out and shows a note of its
length, the export and the comparison use the whole message. The events of the session are kept from the moment the app starts, so the
Events page has them when it is opened after they were raised.

Build and run it on Windows with the .NET 10 SDK: `dotnet run --project OBSClient.TestApp -p:Platform=x64`. Every release has it as a
download (`OBSClient.TestApp-<version>-win-x64.zip`), and every build of CI publishes it as the artifact `OBSClient.TestApp-win-x64`
(kept for two weeks). Both are unpackaged and self-contained: unzip it and start `OBSClient.TestApp.exe`; nothing else has to be
installed. CI also starts the app with `--smoke-test <log>`, because the XAML of an app is only read when it
runs: the app opens every page, builds, fills in and reads the editor of every request, and then goes the whole way against a
simulated OBS Studio (the fake server of the tests): it connects through its own Connection page, sends requests through the
Explorer, sends a batch, receives events and checks the Log. The pictures it takes of the pages are the artifact
`test-app-smoke-test`, which is how the design can be looked at without running the app.

The requests and events of the app come from `OBSClient.TestApp/Generated/ProtocolCatalog.g.cs`, which the generator writes (see
above), so a new request of a new protocol version shows up in the app by itself. The parts of the app that do not depend on WinUI
(the catalog, the arguments, the comparison of JSON, the export) are also compiled into `OBSClient.Tests`, so they are tested on
every platform.

### Captures of a real OBS Studio

The protocol documents the members of a response and of an event, but only describes nested objects in prose. `OBSClient.Tests/Fixtures/obs-capture-*.json`
hold what a real OBS Studio answered to the `Get` requests and sent as events, and `ObsStudioCaptureTests` reads each of them with the client
and fails when a member that OBS Studio sent is not given back, or became another kind of value. To add a capture (another version of OBS
Studio, another platform, a scene with more in it: scene items, filters, a media source):

1. Start OBS Studio with the WebSocket server on, and put in it what you want captured.
2. `pwsh tools/capture/obs-capture.ps1 -Password <password>` sends read-only requests (no stream key, no screenshots) and listens for events
   for a while. It writes `./obs-capture`, which holds your scenes and your machine and must not be committed (it is in `.gitignore`).
3. `python tools/capture/make-fixture.py obs-capture OBSClient.Tests/Fixtures/obs-capture-<obs version>-<platform>.json` keeps what was
   answered with success (and the events) and replaces what identifies the machine. Read the fixture before you commit it.

A scene with nothing in it has little to capture, so the script can fill one: with `-WithSampleContent` it creates a scene of its own
(`obs-capture-sample`) with scene items, filters, a media source and a transform, changes some of it (which causes events), and removes all
of it again at the end, also when something fails. It only touches what it created, never switches scenes (so nothing reaches a stream or a
recording), and it says what to remove by hand if OBS Studio stops answering before it is done. The events are subscribed to all, including
the high-volume ones; `-MaxEventsPerType` (5) limits how many of each type are kept.

### Live tests (a real OBS Studio)

The tests in `OBSClient.Tests/Live` talk to a real OBS Studio, which is what the other tests can only imitate. For every `Get` request that needs
no parameters they compare what OBS Studio sent with what the client gives back, member by member and value by value; they create, change, rename, switch to and remove a scene with
an input and check that every event is raised as OBS Studio sent it; and they try what only a real server shows: a wrong password, a handler
that waits for the answer of another request, a batch that is cancelled or that fails, and `Reidentify`. They are **skipped, quietly,** unless
`OBS_LIVE_PORT` is set, so `dotnet test` and CI do not need OBS Studio.

`pwsh tools/live/run-live-tests.ps1 -ObsPath <the folder of an OBS Studio>` runs them. Several versions of OBS Studio can be installed (and
running) on one machine, and the arguments of a start decide which configuration, with the scenes in it, an instance uses, so the script is strict:

- It copies the programs of that OBS Studio to `%LOCALAPPDATA%\obsclient-live` (without its configuration: the original is only read) and starts
  **the copy, always with `--portable`**, with a new configuration for every run. It never starts the virtual camera.
- The copy gets a WebSocket port of its own: a free one, never the default 4455 that another instance may use. The script checks that the copy
  is the only process that listens on it, and it stops only the process that it started.
- One run at a time uses that folder: the script holds a lock on it (`.lock`), and a second run says so and ends, instead of stopping the
  OBS Studio of the first one and replacing its files. A crash leaves nothing to clean up; give a second run another `-CacheDirectory` to
  have two at once.
- The tests that create and remove scenes and inputs need `OBS_LIVE_ALLOW_CHANGES=1` **and** `OBS_LIVE_COLLECTION`, the name of the scene
  collection of the OBS Studio of the run, and refuse to change an OBS Studio that has another scene collection as its current one (a test checks
  that). The script names the scene collection after the run. What a test creates is named `obsclient-live-…` and removed again.

To point the read-only tests at an OBS Studio of your own, set `OBS_LIVE_PORT` and `OBS_LIVE_PASSWORD` (and `OBS_LIVE_HOST`); the tests that
change something stay skipped. `-WebSocketDebug` has the copy of OBS Studio log every message of its WebSocket server, to see what it did.

**The model tests** (`LiveModelTests`) use the model (`ObsModel`) against the OBS Studio of the run, and the plain client plays the
user in OBS Studio: after each step the model has to equal what OBS Studio holds (`AssertModelEqualsObsAsync`). They check what the model assumes
of OBS Studio where the simulation only had what was read in its source: when a name is taken, what a removed scene or input does to its name
(and what a scene that was removed and is kept alive answers: it refuses `RemoveScene` again with 701), and what OBS Studio does with the program
scene when it is removed. A copy of OBS Studio that was just started is slow at its first changes (its list of scenes was late by 8 to 23 seconds,
because it is made from the user interface), so the first connection of a run makes and removes scenes until OBS Studio answers three times in a
row within half a second (`LiveModel.WarmUpAsync`), and no test pays for it. `OBS_LIVE_WIRE_LOG=1` has them write every message that goes over the
wire into the output of the test, with the time (what a slow OBS Studio looks like from the outside); it is off by default, because the output of a
test is part of the log of CI. They follow scenes and inputs by UUID, so they are skipped against OBS Studio 30.0.2, like the other tests that need
UUIDs.

**The canvas tests** (`LiveCanvasModelTests`) need canvases, and OBS Studio makes a canvas only for a plugin or a script that asks (in its source the
frontend calls `AddCanvas` only for `obs_frontend_add_canvas`, and obs-websocket has no request that makes one). So `run-live-tests.ps1` makes a second scene
collection for the run, which saves one canvas and loads a Lua script (`tools/live/canvas-driver.lua`): the Lua script makes, renames, removes and releases canvases
when the test writes a command to a line of a file, and answers in a second file next to it (what OBS Studio then lists, and says with its events, is what the model
has to follow). `run-live-tests.ps1` sets `OBS_LIVE_CANVAS_COLLECTION` (the name of that collection), `OBS_LIVE_CANVAS_COMMANDS` (the file of the commands) and `OBS_LIVE_CANVAS_SEEDED` (the canvas that the
collection saves: its name, its UUID and its flags, separated by a bar). Without them (CI does not set them) that test is skipped; the other one, which compares the main canvas with what the plain
client lists, runs against every OBS Studio (it expects no canvases of an obs-websocket before 5.7.0). The test loads the collection with the Lua script and puts the first collection back. It needs scripting
in OBS Studio (the Windows build has it).

**The soak test** (`LiveSoakTests`) runs for minutes, and only when `OBS_LIVE_SOAK_SECONDS` says for how long: `-SoakMinutes 30` does that
(`-Filter "FullyQualifiedName~LiveSoakTests"` runs only that test). The client connects to OBS Studio through a proxy (`ChaosProxy`) that cuts
the connection with a reset, stalls it, and refuses it, at random, while the client asks OBS Studio things all the time (requests, a batch, an
event that OBS Studio sends back). It has to go on working: every call ends within the request timeout, in a failure that says that the
connection is gone; every connection that ended is reported with `ConnectionClosed`; the client is connected again, and does what it did, when
the trouble stops; and its memory, its threads and (on Linux) its file descriptors do not grow with the number of connections. It only reads
from OBS Studio (and broadcasts a custom event, which OBS Studio forwards and forgets). The seed of the chaos is in the output of the test;
`OBS_LIVE_SOAK_SEED` runs the same chaos again. The proxy itself is tried on every build (`ChaosProxyTests`, with the fake server).

`.github/workflows/live-obs.yml` runs the same tests on Linux in CI, against **two** OBS Studios: the newest release (from the PPA of the OBS
project) and the one that Ubuntu 24.04 has itself, OBS Studio 30.0.2 with obs-websocket 5.3.4 (the two jobs are called *Live tests - newest OBS Studio
(OBS PPA, Linux)* and *Live tests - older OBS Studio 30 (Ubuntu 24.04, Linux)*; the PPA only keeps a version for a month, so it
cannot be asked for an older one, and Ubuntu has no packages of 28 and 29). Each runs in a virtual display (Xvfb), with its own configuration and
port (the runner is thrown away, so nothing is at risk there); the configuration is written in the files of both generations (`global.ini`, with
the settings of obs-websocket 5.3, and `user.ini` and `config.json`). obs-websocket has UUIDs from 5.4.0 (OBS Studio 30.1.0), so the leg of 30.0.2
sets `OBS_LIVE_UUIDS=0` and the tests that follow scenes and inputs by UUID are skipped there. It is experimental and **not a required
check**. It runs when the client, its tests, the live tests or the workflow change, every week, and on request (*Actions, Live OBS tests, Run workflow*); a scheduled run
that fails opens an issue (or adds to the open one). The log of each OBS Studio is an artifact of the run. The weekly run, and a run on request,
also run the soak test, for 10 minutes, against the newest one (the *Run workflow* form asks for the number: 0 leaves it out, 20 is the most); a pull request does not.

### The documentation site

The site at <https://tinodo.github.io/obsclient/> is built with [DocFX](https://dotnet.github.io/docfx/), which is pinned in
`.config/dotnet-tools.json`.

| Where | What |
| --- | --- |
| `docs/index.md` | The home page. |
| `docs/articles/` | The guides, in Markdown; its `toc.yml` is the table of contents. |
| `docs/api/index.md` | The introduction of the API reference. The reference itself is **generated** from the XML documentation comments in the source of `OBSClient`; the generated YAML is not committed. |
| `docs/template/public/` | The theme: `main.css` and `main.js`, on top of the modern template of DocFX. |
| `CHANGELOG.md` | Copied to the site as its changelog page (the copy, `docs/changelog.md`, is not committed). |

Build it, and look at it, on any platform with the .NET SDKs (8.0 and 10.0) and Python 3:

```shell
python tools/docs/build.py --serve     # builds docs/_site, checks its links, and serves it at http://localhost:8080
```

The build fails on a DocFX warning (such as an `xref:` that cannot be resolved or a link to a file that does not exist) and on a link of the
result that leads nowhere. A pull request that changes `docs/`, the library, the
changelog or the tooling runs the **Docs** workflow, which builds the site and uploads it as the artifact `docs-site`; a push to `main`
publishes it to GitHub Pages (Settings → Pages is set to deploy from GitHub Actions).

Documentation comments (`///`) are documentation: they become the API reference. Say what a member does and returns, say when it throws,
and cross-reference with `<see cref="…"/>`. The comments of the generated code come from the protocol definition; do not edit them, change the
overlay or the generator. When a change alters how the library is used, update the article that explains it too.

## Making changes

- Keep changes focused; avoid unrelated refactors in the same PR.
- Follow the existing code style (see `.editorconfig`) and the patterns already used in neighboring files.
- Add or update XML doc comments for any public API you touch.
- Add tests for new behavior and for bug fixes (a regression test that fails before your fix and passes after it).
- Update `README.md` if you change public API surface or behavior, and the articles in `docs/` if you change how the library is used.
- Start closed: a new class is `sealed`, and a new type is `internal` unless an application needs it. Opening one later breaks nobody, but a
  type that is public cannot be made internal, and a class that others can derive from cannot be sealed, without breaking someone. The
  tests in `OBSClient.Tests/Unit/PublicApiTests.cs` fail for a class that is not sealed, for a public message or interface that is not
  on their list, and for a public type that nothing in the API uses; one that should be public or open on purpose is added to them in the
  same pull request, with the reason.

## Pull requests

- The checks of `main` must pass before a PR can be merged: *Build & Test* on Ubuntu and Windows, *Build Test App (WinUI 3)*, *CodeQL* and
  *Pack (single assembly)*, on a branch that is up to date with `main`. Every conversation on the pull request, the comments of the Copilot
  review included, has to be resolved. The other checks (macOS, the docs build, the live tests) are not required, but read them: they are
  there for a reason.
- GitHub Copilot automatically reviews pull requests in this repository; please address or respond to its comments.
- Describe what changed and why; link the related issue if any.

## Dependency updates

Dependabot (`.github/dependabot.yml`) looks at the GitHub Actions of the workflows and at the NuGet packages (the three projects of
`OBSClient.sln` and the DocFX tool of the documentation) every Monday morning. The routine updates of each ecosystem come in one pull
request: all the actions together, and all the minor and patch updates of the packages together. A major update of a package gets a pull
request of its own, so that it can be read before it is merged; the default limit of five open pull requests per ecosystem is not changed,
because a lower one would let an unmerged major update hold back the routine ones. A package or action release has to be a week old before it
is proposed (the *cooldown*), which keeps one that was published by mistake, or with malicious code, out of the repository in most cases.
Security updates are not delayed. Dependabot alerts and security updates are on.

**The actions are pinned.** Every `uses:` in `.github/workflows` is the full commit SHA of a release, with the version in a comment
(`uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1`), and the repository setting *Require actions to be pinned to a
full-length commit SHA* makes a workflow fail when one is not. A tag of an action can be moved to other code, a commit cannot, which matters most
for `publish.yml`: its jobs hold the token that becomes a nuget.org API key. When you add or change a step, look the SHA up with
`gh api repos/OWNER/REPO/commits/vX.Y.Z --jq .sha` (the tag in the comment has to point at it); Dependabot keeps both the SHA and the comment
current, so every release of an action, also within a major version, comes as a pull request.

These are pull requests like any other: CI builds and tests them, and the Docs workflow builds the site when DocFX is updated. Read the
release notes of a major update before you merge it, and be careful with the actions of `publish.yml`: a change to that workflow is only
exercised when a version tag is pushed, or by a dry run (see *Releasing*), so do a dry run after you merge an update of one of its actions.

**Dependency review.** The *Dependency review* workflow (`.github/workflows/dependency-review.yml`) runs
[`actions/dependency-review-action`](https://github.com/actions/dependency-review-action) on every pull request: it compares the
dependencies of the pull request (the NuGet packages of the projects and the actions of the workflows) with those of `main`, and fails when
the change brings in a package with a known vulnerability of moderate severity or worse, whatever scope the dependency graph gives it (the
action only looks at runtime dependencies unless it is told otherwise, so the workflow names all the scopes). Dependabot's pull requests are
checked like any other. It only sees what the dependency graph of GitHub lists, and that does not include the DocFX tool of the documentation
(`.config/dotnet-tools.json`; `gh api repos/tinodo/obsclient/dependency-graph/sbom` does not list it): Dependabot still proposes its new
releases, but this review does not check them for vulnerabilities, so read the release notes of a DocFX update (it builds the site, and
nothing of it ships in the package). Nor does it find a vulnerability in an action: GitHub documents that its alerts for actions are only
generated for actions that use semantic versioning, not SHA versioning, and the actions here are pinned to a commit (see above), so read the
release notes of an update of an action too (the pinning stays: it is what keeps a moved tag out). The review is advisory, like the macOS
job: it is not one of the required checks of `main`, because it needs the dependency data that GitHub computes after a push (the workflow
waits for it for up to three minutes), and a check that waits for a service should not be able to hold up every merge. Read what it says
before you merge a pull request that it failed.

The one dependency of the library, `Microsoft.Extensions.Logging.Abstractions`, is part of what its users get with it, so it is asked for at
the oldest version that has what the library uses (8.0.0): a library that asks for a newer one makes every application that uses it
update too. No version update is proposed for it, whatever the version (a security update still is, see `.github/dependabot.yml`);
raise it by hand when the library needs something that a newer version has.

**Markdig is held at the version that nuget.org runs.** `ReadmeTests` (in `OBSClient.Tests`) parse the README the way nuget.org does, so the
Markdig that they use has to be the one of nuget.org, and that is not the newest: `Markdig.Signed` 0.37.0 in the `Directory.Packages.props` of
[NuGetGallery](https://github.com/NuGet/NuGetGallery), checked on 2026-11-02 (`Markdig` 0.37.0 is built from the same source commit). A newer
version can read something differently from what nuget.org shows, and a published version cannot be changed. So no version update is proposed
for it (a security update still is, see `.github/dependabot.yml`), and a test fails when its version is changed. When NuGetGallery raises it
(`gh api repos/NuGet/NuGetGallery/contents/Directory.Packages.props -H "Accept: application/vnd.github.raw"` shows it), raise the version in
`OBSClient.Tests/OBSClient.Tests.csproj` and in `ReadmeTests`, and run those tests.

**The restores are locked.** `OBSClient` and `OBSClient.Tests` record the packages that a restore gets, each with a hash, in a `packages.lock.json`
next to the project (`RestorePackagesWithLockFile`), and the restores of CI and of the release (`build.yml`, `publish.yml`) run with `--locked-mode`.
A restore that would get another version, other content under the same version (error NU1403), or that finds a lock file that no longer matches
the project (NU1004) fails instead of building with what it got. This does not pin more than before (NuGet already restores the lowest version that
satisfies a requirement): what it adds is the check of the hash, and a restore that fails when the dependencies change without anyone seeing it.
It is also what the *Pinned-Dependencies* check of the OpenSSF Scorecard asks of a `dotnet restore`.

So a change of a `PackageReference` comes with its lock files: run

```shell
dotnet restore OBSClient/OBSClient.csproj --force-evaluate
dotnet restore OBSClient.Tests/OBSClient.Tests.csproj --force-evaluate
```

and commit the `packages.lock.json` files that changed (the tests also get the dependency of the library, so a change of the library changes both).
Dependabot updates the lock files together with the project file where it can, but not always (it has had gaps with a project that only gets a
package through a project reference): when a pull request of Dependabot fails the *Restore* step with NU1004, run the commands in its branch and
push the result. The test app (`OBSClient.TestApp`, which restores a graph for each platform), the samples and the DocFX tool are not locked.

## OpenSSF Scorecard

The *Scorecard* workflow (`.github/workflows/scorecard.yml`) runs the [OpenSSF Scorecard](https://scorecard.dev) on every push to `main` and every
Wednesday: automated checks of how the project is run (pinned actions, the permissions of the workflow tokens, dependency updates, code scanning, a
security policy, and more), each with a score from 0 to 10. The findings are in the code scanning alerts of the repository (*Security*, *Code
scanning*, the tool *Scorecard*), and the results are published at <https://scorecard.dev/viewer/?uri=github.com/tinodo/obsclient>. The score is a
prompt for improvements and not a gate: nothing fails a pull request because of it. Some of the checks cannot be met by a project with one
maintainer (a second reviewer for every change, contributors from several organizations), so a score of 10 is not the goal: the findings that
can be acted on are.

Scorecard only accepts the results of a workflow that keeps to its rules: no `env` or `defaults`, no write permission on the workflow as a whole,
`id-token: write` on its one job, and in that job only the actions checkout, upload-artifact, codeql-action/upload-sarif and scorecard-action.
So do not add steps to `scorecard.yml`. Its *Token-Permissions* check also looks at the other workflows: they ask for read access at the top
(`permissions: contents: read`) and give a write permission to the one job that needs it.

## Repository settings (maintainers)

These settings are not in the repository, so this table is where they are written down: if you change one, change the table too (`gh api
repos/tinodo/obsclient/rulesets` and `gh api repos/tinodo/obsclient/actions/permissions/workflow` show what is set).

| Where | What | Why |
| --- | --- | --- |
| Settings, Rules: *Require CI and Copilot review on main* | A pull request is required (no approval: there is one maintainer). The checks listed under *Pull requests* must pass on a branch that is up to date, and the conversations must be resolved. Copilot reviews every push. `main` cannot be deleted or force-pushed. The owner can bypass the rules | `main` only gets what CI has built, tested and scanned. The bypass is for a broken pipeline, not for a pull request whose checks have not passed |
| Settings, Rules: *Release tags are immutable* | The tags `v*` cannot be deleted or moved. The owner can bypass, which the recovery under *When it fails* needs | A tag names what was published and what the release was built from: the publish workflow checks that it did not move |
| Settings, Actions, General | The token of a workflow is read-only by default (each workflow and job asks for what it needs with `permissions:`), a workflow cannot approve a pull request, and an action must be pinned to a full-length commit SHA | A workflow, or an action in it, only gets what it asks for, and cannot approve its own pull request |
| Settings, General | The head branch of a pull request is deleted when it is merged. Squash, merge and rebase are all allowed | No stale branches |
| Settings, Code security | Dependabot alerts and security updates, secret scanning with push protection, and private vulnerability reporting are on | See `SECURITY.md` and *Dependency updates* |
| Settings, Pages | Source: GitHub Actions | The *Docs* workflow deploys the site |
| Settings, Environments | `release` (see *Releasing*) and `github-pages` | |

## Releasing (maintainers)

Publishing is one workflow, `.github/workflows/publish.yml`, started by pushing a version tag. It checks the version and the
changelog, packs **once** (the package, and next to it its symbols), checks that the package is a single assembly, builds the test app,
attests where the files come from (see *Build provenance*) and writes the notes of the release. Then it waits for your approval, pushes
that same `.nupkg` to nuget.org and, once that lists it, to GitHub Packages, and creates the GitHub release with the notes, the package,
the test app and the attestation of the files (`OBSClient.X.Y.Z.intoto.jsonl`, see *Build provenance*).

**Trusted Publishing, in short.** No NuGet API key is stored anywhere. When the nuget.org job runs, GitHub signs a token that says
"this is the workflow `publish.yml` of `tinodo/obsclient`, running in the environment `release`". nuget.org checks that against a
*policy* that the package owner created, and answers with an API key that is valid for one hour. Anything else (another
repository, another workflow, another environment) gets nothing.

### One-time setup

| Where | What | State |
| --- | --- | --- |
| GitHub: Settings, Environments, `release` | Required reviewer (you approve each publish), deployments only from `v*` tags and from `main` | done |
| GitHub: environment secret `NUGET_USER` | The nuget.org **profile name** of the package owner: `tinod`. Not the GitHub name `tinodo`, and not an e-mail address | done |
| nuget.org: Account, Trusted Publishing, Add policy | Repository Owner `tinodo`, Repository `obsclient`, Workflow File `publish.yml` (file name only, not the path), Environment `release`. Allow pushing new versions of existing packages, for the package `OBSClient` only | **only the package owner can do this** |

A policy for a public repository is active at once. The package ID `OBSClient` is already yours, so nothing has to be reserved.

### Each release

1. Bump `<Version>` in `OBSClient/OBSClient.csproj` (and the version in the *Installation* of the README), write the section of that
   version in `CHANGELOG.md` and give it its date (`## [4.0.0-rc.1] - 2026-11-03`), and merge to `main` with a pull request. That
   section is the text of the GitHub release: what is new, what breaks, what is fixed. A version without a section that has a date is
   refused by the first job of the workflow, before anything is built. Read what the docs say about the version as well:
   `git grep -n -i -E "\bbeta\b|prerelease|release candidate"` (outside the changelog, the tools, the tests and the workflows) finds
   the README and the pages of the docs that call the current version a beta, a release candidate or a prerelease, or that tell how to
   install it. What is history (what happened in an earlier version) stays.
2. Optional, and worth it after a change of the workflow or of one of its actions: a **dry run**. Actions, *Publish Package*, *Run
   workflow*, pick the branch (or `main`; never a tag, which the workflow refuses), tick *Dry run*. It does everything up to the approval,
   for what is on that branch: it checks the version and the changelog, packs, builds the test app, attests and verifies the files, shows
   the release as it will be made in the summary of the run, and makes a draft release to prove that one can be made (which is deleted
   again). It publishes nothing and needs no tag.
3. `git switch main && git pull && git tag vX.Y.Z && git push origin vX.Y.Z` (the tag has to equal `<Version>`). A release is only ever
   made by a run of its own tag, because the attestation of its files (see *Build provenance*) says which ref and which commit the run
   was for: the push starts it, and a run that is started by hand (*Run workflow*) has to have *Use workflow from* set to the tag, and
   not to a branch (the first job refuses it). There is no input for a tag.
4. Open the run in the Actions tab. The *Check the version*, *Pack*, *Build the test app* and *Prepare the release* jobs run first (the
   package and the test app are artifacts of the run; download them if you want to look). The *Publish to NuGet.org* job then waits for
   you: **Review deployments**, **Approve and deploy**. That one approval is the gate of every channel: GitHub Packages and the release
   follow once nuget.org lists the version.
5. The *Publish to NuGet.org* job checks that the tag still points at the commit that was packed, pushes the package, **waits until
   nuget.org lists the version** (it validates a package first, which takes a few minutes), **checks that the package that nuget.org
   serves is the one that was packed** (`tools/compare-published.py`: file by file, nuget.org adds only its signature), and then pushes
   the symbols. *Publish to GitHub Packages* follows. When both are done, the *Create the GitHub release* job makes the release: titled
   with the tag, a prerelease when the version has a suffix, with the notes, three files, `OBSClient.X.Y.Z.nupkg` (the package that was
   published), `OBSClient.TestApp-X.Y.Z-win-x64.zip` (the test app) and `OBSClient.X.Y.Z.intoto.jsonl` (the attestation, see *Build
   provenance*), and the SHA-256 of all three in its text. Have a look at it.

Only one run for a version is active at a time (the workflow has a concurrency group per tag): a second run for the same tag waits for
the first to end, and then stops at the first job, because nuget.org lists the version by then. A run that waits for your approval holds
its turn: cancel it before you start over.

**Prereleases.** A version with a suffix (`4.0.0-beta1`, tag `v4.0.0-beta1`) goes through the same workflow. nuget.org lists it as a
prerelease, which `dotnet add package OBSClient` and the NuGet UI skip unless they are asked to include prereleases, so what people
get by default stays the latest stable version. A version cannot be reused: a fixed beta is `4.0.0-beta2`, and the stable release is `4.0.0`.

**Symbols.** Next to the package the workflow builds `OBSClient.X.Y.Z.snupkg`: the debug symbols (PDB) of each target framework, with
[Source Link](https://learn.microsoft.com/dotnet/standard/library-guidance/sourcelink), so that a debugger can step into the library and
show the source of the commit that was built. nuget.org serves them from its symbol server (Visual Studio: *Tools, Options, Debugging,
Symbols*, tick *NuGet.org Symbol Server*). `tools/verify-package.py` makes sure that the symbol package is there, that it holds nothing
but the PDBs, and that they carry Source Link (and that the package itself has no PDB). The symbols are pushed once the package is
listed, and a failure to push them is a warning, not a failed release.

**Build provenance.** The *Prepare the release* job makes a signed
[build provenance attestation](https://docs.github.com/en/actions/concepts/security/artifact-attestations) (`actions/attest`) for the
package, its symbols, the test app and the library in the package (`lib/net10.0/OBSClient.dll`), and
then checks each of them with `gh attestation verify`, before anything waits for your approval. An attestation is GitHub's statement
that this workflow of this repository made a file, from this commit and ref, on a GitHub-hosted runner. It is signed with a certificate
that Sigstore issues for that one run, and kept with the repository (and, as the repository is public, in a public transparency log). It
is made in a job of its own: that job restores and builds nothing, and the jobs that do have no `id-token` permission, so no package that
a build pulls in can ask for the token that signs. This is how anyone checks a download, and the notes of every release say so, with its
version:

```shell
gh attestation verify OBSClient.X.Y.Z.nupkg --repo tinodo/obsclient --signer-workflow tinodo/obsclient/.github/workflows/publish.yml --source-ref refs/tags/vX.Y.Z
```

The attestation is a file of the release as well: *Prepare the release* writes the Sigstore bundle of the one attestation (it covers all the
files) as `OBSClient.X.Y.Z.intoto.jsonl` (JSON Lines, and the name that tools and the OpenSSF Scorecard look for as a provenance file), checks
every file against that file too (`gh attestation verify <file> --bundle OBSClient.X.Y.Z.intoto.jsonl ...`, which does not ask GitHub for
the attestation), and the release has it as an asset, with its SHA-256 in the notes. So the evidence stays with the release, and a download
can be checked from the release alone.

`--source-ref` is what tells a release from a dry run. A release is only made by a run of a tag, and a dry run is only of a branch (the
first job refuses the other way round, each), so the ref of an attestation says which of the two made the files, and the command above,
which asks for a tag, never accepts the files of a dry run. nuget.org signs the package that it serves,
which changes that file and not what is in it: the `.nupkg` from nuget.org does not verify (the one on the release page does), and the
library in it does. After a restore, the same command on `~/.nuget/packages/obsclient/X.Y.Z/lib/net10.0/OBSClient.dll` checks the library
that runs.

### When it fails

Re-run the **failed jobs** in the Actions tab (not *all jobs*, and not a new run for the tag): they use the commit and the artifacts of
that run (kept for 90 days), so what is finished is what was built. Never delete and re-tag once something was published; the one case in which a tag
may be moved is in the table (the first job refuses the version, so nothing was published).

| Symptom | Cause |
| --- | --- |
| `NuGet/login` fails with 403 | The job lacks `id-token: write` (it has it), or `NUGET_USER` is wrong: it must be the profile name `tinod` |
| No matching policy | The policy on nuget.org differs from the workflow: owner, repository, file name (`publish.yml`) or environment (`release`) |
| Push is unauthorized | The policy is not owned by the account that owns the package, or its scope does not allow new versions of `OBSClient` |
| The job never starts | It is waiting for your approval |
| The first job (*Check the version*) refuses the release | The run is of a branch and not of a tag (push the tag, or start the workflow with *Use workflow from* set to the tag; to try it on a branch, tick *Dry run*), or it is a dry run of a tag (a dry run is of a branch), or the tag is not `vX.Y.Z` (or `vX.Y.Z-suffix`), differs from `<Version>`, is not on `main`, or `CHANGELOG.md` has no section for the version, or the section has no date (`Unreleased`). Nothing was published. Fix it on `main`, move the tag to the new commit (`git push origin :refs/tags/vX.Y.Z`, `git tag -d vX.Y.Z`, tag again), and push it |
| The first job says that nuget.org lists the version already | A version is never built again: the package that was published can never be replaced, so a new build could not be matched with it (the symbols, the test app and the files of the release would come from another build). To finish a release that failed after the push, re-run the **failed jobs** of its run |
| *Verify the tag still points at the commit that was packed* fails | The tag was moved while the release waited for your approval. Nothing was published (GitHub Packages and the release wait for nuget.org, so this is the first thing that is checked); release a new version |
| *Verify the tag still points at the commit that was released* fails (in *Create the GitHub release*) | The tag was moved after the package was published. The release was not made. Move the tag back to the commit that the message names (`git push --force origin <commit>:refs/tags/vX.Y.Z`) and re-run the job, or make the release by hand |
| *Wait until NuGet.org lists the version* fails | nuget.org did not list the version within 30 minutes: it may have failed its validation (look at the page of the version; you also get an e-mail). Re-run the job when it is fine |
| *Attest where the files come from* fails (in *Prepare the release*) | Most likely the job lacks `id-token: write` or `attestations: write` (it has both), or GitHub or Sigstore did not answer. Nothing was published: the approval comes after this job. Re-run the failed job |
| *Verify the attestations* fails (in *Prepare the release*) | GitHub has no attestation for a file that matches this run (the output of the failed file says which check did not hold: the workflow, the ref, the commit, a self-hosted runner, or no attestation at all). Nothing was published. Re-run the failed job, which makes the attestations again |
| *Verify that NuGet.org serves the package that was packed* fails | nuget.org lists this version, but not the package that this run packed: another run, or an earlier attempt for the same version, published first (the push skips a duplicate). The step names the files that differ. Nothing after it ran: no symbols, no GitHub Packages, no release. Find the run that published, and if that package is the wrong one, release a new version (a published version can never be replaced) |
| A warning that the symbols were not pushed | The package is published. Re-run the *Publish to NuGet.org* job: it skips the package as a duplicate and pushes the symbols |
| *Create the GitHub release* fails | Re-run it. It updates a release that exists (a draft too: it is published after its files are uploaded), so it is safe after a release that was made by hand. A release is only made the latest one when its version is the newest stable one |

A published version is **permanent**: nuget.org lets you unlist or deprecate it, never delete or replace it. If a release is wrong,
publish a fixed one.
