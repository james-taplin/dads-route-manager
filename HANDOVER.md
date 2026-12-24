# Yet Another Route Setter 0.5.0

Refactor and performance pass on the local branch `performance-refactor`, asked for by James so that slow PCs can use 5 km or Max. Adds a 5 km managed distance. The default stays at 1.5 km. Installed on 22 December 2026 (DLL and Info.json only, hashes match the build). James drove a full session at Max the same evening and found it much better than before; see "In-game measurements". 0.4.4 and its settings are backed up in `Derail Valley\.codex-mod-staging\YetAnotherRouteSetter-0.4.4-backup`. 

## Release preparation, 24 December 2026

James reports that the installed 0.5.0 works well and wants it on Nexus for Christmas. `dist/YetAnotherRouteSetter-0.5.0.zip` holds the exact installed DLL and Info.json (hashes compared). Zip SHA-256: `4ce2ec981f8cde0bd88490c9d23b5cbd487c8398613c5b8b15a2ba7074bf7ea1`. The 106 offline checks passed again and a clean export of the source built without warnings. The README is rewritten for 0.5.0 and the Nexus page text is in `release/NEXUS_DESCRIPTION.txt`.

Pushed to `main` and published on GitHub on 24 December 2026 with James's approval, tag `YetAnotherRouteSetter-v0.5.0`. Not yet uploaded to Nexus. Nexus requires AI use to be disclosed on upload.

## Source layout

- `Main.cs`: UMM entry points, the half-second check and the public members other mods read.
- `Route.cs`: the plan and the look-ahead. The only place that changes points.
- `Planner.cs`: shortest route over the native connections.
- `Protection.cs`: what AI Traffic, DV Live CTC, DV Signals and `TrackRestriction` subscribers say about a track, points or signal.
- `Guides.cs`: the rail and map lines.
- `JobLeg.cs`, `Radio.cs`, `Preferences.cs`: job tasks, radio menus and the saved distance.

## What made it cheaper

- Occupancy comes from the game's own `RailTrack.BogiesOnTrack()` sets for the tracks ahead. 0.4.4 went through every bogie of every car on each check.
- Everything the plan fixes (points, legs, wheel sets, signals facing the train) is looked up once when the route starts. A check then only reads it.
- DV Signals is read through typed delegates, once per route. Signals elsewhere are skipped by track.
- The planner uses a binary heap and exact-case name tests. Ignoring case was about 50 times slower on the game's runtime.
- HUD, radio and status text is put together only when something reads it.
- A job's task tree is read again only once one of the current leg's tasks is no longer in progress.
- The map is found through the subscribers of `FastTravelDestination.DestinationUpdated`. 0.4.4 searched every loaded object for one every 30 seconds while the map was stowed.
- The rail line has a vertex every 4 m, set in one call, and moves with the game's origin-shift parent. The map line has one every 30 m, not 15 m.

## Measurements

Medians on the game's own Mono runtime with the real DV, DV Signals 1.1.3 and AI Traffic 0.3.0 code, 2,479 tracks, 708 junctions, 1,560 signals and 500 cars, on an i7-13700HX. Calls into the Unity engine were stubbed, so rendering and engine costs are not included. Harmony patches were not applied either, so the AI Traffic hook described under "In-game measurements" is missing from both columns.

| | 0.4.4 | 0.5.0 |
|---|---|---|
| Check at 1.5 km | 43 µs | 3 µs |
| Check at 5 km | 58 µs | 7 µs |
| Check at Max, 20 km route | 119 µs | 23 µs |
| The same three with cold CPU caches | about 130, 140 and 260 µs | about 25, 35 and 80 µs |
| Memory allocated per check | about 300 bytes, 900 on a job route | none |
| Starting a 20 km route | 18 ms and 3.5 MB | 1.1 ms and 0.23 MB |
| First route of a session | 47 ms | 21 ms, mostly one-off compilation |

While the map is stowed, looking for it allocates a few dozen bytes per check.

## In-game measurements

James's session of 22 December 2026, 22:38 to 23:38, managed distance Max, DV Memory Optimiser 0.3.0 with DVPerfProbe in mode 1. 178 windows of 20 seconds, 143 of them with a route active. One run on one PC, with about 2,490 methods hooked by the profiler.

- The average frame was 33.05 ms, nearly all main-thread work. YARS took about 0.023 ms of it, including what other mods add to its calls (0.07%).
- A typical check takes about 0.3 ms: about 0.03 ms in YARS, and about 0.28 ms in AI Traffic's postfix on `JunctionSwitcherManager.IsSwitchingAllowed`. The postfix scans for trains near the points and costs about 65 µs for each set of points checked. 0.4.4 made the same call. The longest check was about 1 ms.
- Starting the first route took 23 ms once. Later plans took 2 to 5 ms.
- Median main-thread work was 31.7 ms with a route and 34.5 ms without. Location explains the difference, but it shows no route cost large enough to see.
- YARS was among the three heaviest methods in one of about 2,740 logged frames of 50 ms or more.
- The line renderers' drawing cost is not measured separately.

Left as it is on purpose. Skipping `IsSwitchingAllowed` for points that are already set would remove most of what is left, but the look-ahead could then pass points an AI train is standing on, for about 0.02 ms a frame.

## Evidence

- 106 offline checks passed and the Release build had no warnings.
- 0.4.4 and 0.5.0 were run on the same 20,000 random layouts with random traffic, reservations, locks, signals, speeds and movements, on the game's runtime. All 122,175 outcomes led to the same decision, including every change of points. In 55 of them a different reason was named because two applied at once. Four faults planted on purpose were all caught. Job routes, CTC and multiplayer reservations were not part of this comparison. The offline checks cover all three.
- Both guide lines were compared with 0.4.4 on a winding route. The rail line stayed within 4 cm and the map line within 2 m on the ground.
- The CTC bindings were checked against the test fixture and by reading DVDispatchATC 0.5.3. The mod itself is not installed.

## Behaviour that differs from 0.4.4

- Any change to a set of points on the route, not only to the planned leg, stops control with "Track layout changed".
- When several holds apply, traffic is still named first. The rest are named in the order they are found.
- The reflection fallbacks are gone. If an update to one of the optional mods changes a member the mod reads, the route stops with the error.
- "Abandoned" and "Derail-" track names must match in case. Double Track 2.1.1 and 2.2.0 both do.
- A stowed or deleted train can hold its track a few frames longer, because its wheels leave the native sets slightly after the car leaves the car list.

## To check in game

- The same on a slow PC. Only James's PC has been measured.
- The map line appears when the map is taken out, follows the paper and shortens behind the train.
- The rail line sits on the rails and stays there when the world origin shifts.
- NPC traffic, DV Signals reds and AI Traffic reservations still hold, and release within half a second.
- A job with several legs moves on to the next one.
- The new "5.0 km" choice reads correctly on the radio and is kept after a restart.

## 0.4.4

James reported a heavy performance cost and a GC every second or two while a route was managed. It began when 0.4.2 removed the 800 m limit. Player.log showed no YARS warnings and no probes were installed. The cause was found in the source. Each half-second check walked the whole route, and every step allocated:
- branch lists from GetAllOut/InBranches
- a Unity track name string
- an iterator
- two Junction.Branch objects and a closure per junction
- reflection lookups, argument arrays and boxed results for every AI Traffic, CTC and DV Signals check

Plan-fixed data is now precomputed:
- lengths
- junctions
- required branches
- diverging branches

Connections are checked from the RailTrack and Junction fields, matching GetAllNextPotentialBranches. Protection binds typed delegates once, falling back to reflection when a signature does not match, including the DV Signals out parameter and the IAspect interface getter. CheckArea uses typed loops. The radio summary is rebuilt only when the half-second update changes its strings. The world map keeps the scene MapMarkersControllers from one scan and rescans every 30 s, not every 2 s, while the map is stowed.

A modelled 20 km route with 100 aligned junctions and all three protections fell from 315,561 to 839 bytes and from about 703 to 137 µs per tick on .NET Framework, which is not Unity Mono. Unity's name marshalling and GetComponent were not modelled, so the in-game saving may be larger.

The new managed distance setting offers 500 m, 1 km, 1.5 km, 2 km or Max (the 0.4.2 behaviour). James chose 1.5 km as the default, matching the radius within which DV Signals updates controllers. It is set from the radio menu, Controls or UMM and saved in UMM Settings.xml. Points beyond the distance, and tracks past them, are neither changed nor checked for holds.

An unlit DV Signals head no longer counts as a stop. DV Signals 1.1.3 leaves a signal without an aspect when switched off, never updated (it only updates controllers within 1.5 km of the camera, so distant signals can also show stale aspects), with a broken buffer stop, or when no aspect applies. James confirmed unlit means out of use. Holds re-evaluate from scratch every half second, so clearing traffic or a reservation resumes switching on the next check. A train stopped within 10 m of required points still needs them set by hand.

DV Signals reservations no longer hold in single player, at James's request. In 1.1.3 they are made only by players, through the radio reserver, signal buttons and console commands. In a running multiplayer session (MultiplayerIntegration.IsMpRunning) they still hold, because reservations carry no player identity. The radio home screen now reads "Yet Another" on the title line, "Routes and jobs" in the body and "Route Setter" as the action. Other menus keep the two-line title.

Every setting is available on the radio. Managed distance is on the main menu and in Controls. The map and rail line toggles are in Controls while a route is active and last for the session. UMM offers manual track entry, start, pause, clear and managed distance.

79 offline checks passed. The SM roads radio fixture now uses a real junction because a plain track has one outBranch. Installed since, gameplay unverified. Confirm the GC rate with DVPerfProbe on a long route at Max. Confirm that open delegates to the IAspect interface getter bind under Unity Mono; red signals must still hold. Check the map overlay appears within 30 s of taking out a newly spawned map.

## 0.4.3

Installed for James to test (DLL and Info.json only; 0.4.2 backed up outside the repo). In game, trailing points were not set and kept a red approach aspect. Decompiled DV Signals 1.1.3: each trailing branch has its own signal, and that signal is red whenever the points aren't set for its branch (MatchingBranchAspect). Route signals also go red when points further on aren't set (Signal.cs MatchingPath). Route.Tick returned on any red before reaching the points, which deadlocked both trailing and facing points. Now a red signal no longer stops alignment. The mod keeps setting clear points up to the next signal on the route, then reports the stop if it remains. Occupancy, reservations, locks and the switching-allowed checks all still hold. A standing train (under 0.5 m/s) may change points 10 m ahead instead of 35 m, because the branch signals sit close to the frog. 69 offline checks passed. Gameplay unverified: check trailing approaches with DV Signals, a red caused by real traffic ahead, and stopping close to points.

## 0.4.2


The radio title uses two lines. New manual and job routes start armed. Pause persists across job legs. The 800 m cutoff is removed. Each half-second check follows the route until a hold, repeated junction, first required change or destination. The 35 m margin and protections remain. James should check title fit, distant release behind traffic and performance on long routes. No installation or gameplay testing.

## 0.4.1 release history

Continue on `main` in `james-taplin/dads-route-manager`. Use tag `YetAnotherRouteSetter-v0.4.1` and asset `YetAnotherRouteSetter-0.4.1.zip`. Keep the UMM ID `DadsRouteManager` and type `DadsRouteManager.Main` because Dad's Route HUD 0.6.2 looks up both to call `GetHudText`. The assembly and package folder use `YetAnotherRouteSetter`.

All 65 offline checks passed after the rename, including the radio home title. James still needs to verify the longer title fits on the radio and HUD guidance appears in game. No installation was made.

## Double Track 2.2.0 offline compatibility

James has put installations on hold again while DV runs. Installed versions at this checkpoint are Yet Another Route Setter 0.4.0, HUD 0.6.2 and Double Track 2.1.1. Leave game, mods and saves alone until James authorises an installation. The earlier installation authorisation below is historical.

Compared the supplied Double Track 2.2.0 archive with 2.1.1. All 206 pre-existing method instruction listings matched. DoubleTrack.Books redraws the Normal layout junction route map and station booklet pages. These use separate schematic coordinates from MapMarkersController on the geographic world map. Keep native world projection, with no texture replacement or schematic painting. Both terrain.dat and target.csv differ. No conclusion about a save migration or world reset follows from the offline comparison.

The layout assigns [Y]_[SM]_[H-05-S] to a track creation and a rename. Runtime ID duplication is unconfirmed. If multiple tracks share an ID the radio lists each with ordinal and length, retaining the exact selected rail through preview. Removed targets cancel. 64 simulated checks passed, plus 71/71 HUD metadata checks with the supplied 2.2.0 DLL in an isolated fixture. Live rendering, track registration and gameplay remain unverified.

## 0.4.0 — world map and HUD integration

James authorised installation of this pair, superseding the earlier hold. The cyan world map overlay defaults on, projects absolute track geometry through MapMarkersController.GetMapPosition, clips travelled segments and clears on arrival or cancellation. Radio Controls toggles it independently of rail guidance. GetHudText supplies the matching train's plan to optional Dad's Route HUD 0.6.2. The HUD continues to observe actual points separately. Verify both displays in DV with James, including map reopening, station approaches, protected junctions and passenger stage changes. No automatic driving.

## 0.3.0 — guidance checkpoint (historical)

At this checkpoint James was testing installed 0.2.0. RevisedDVRoute was already moved out of Mods. Public main then contained the reviewed 0.2.0 source snapshot and README. The original codex/routing-foundation history stays local. The guidance work originally continued on codex/route-guidance.

Radio and UMM display distance to destination track entry and the next junction along the selected path. Main.RemainingMetres and Main.NextJunctionMetres expose nullable distances for HUD consumers. Controls offers a session toggle for an optional cyan planned-route line, initially hidden, extending up to 500 m along the intended branches even when held. Uses one LineRenderer, native points and origin translation. Line visibility does not indicate signal clearance.

Release compiled cleanly. 51 offline checks passed including forward and rearward spans, distance updates, planned branch clipping and radio line toggle. Unity rendering is excluded from the fixture. Visual alignment, origin shifts, visibility, performance and radio text fit await James's gameplay checks after a separately authorised install.

## 0.2.0 — radio and jobs checkpoint

## Radio and jobs

CommsRadioAPI 1.0.3 is required. Dad's Route HUD, Passenger Jobs and Circle Hauls remain optional. Select Yet Another Route Setter on the radio and activate Open. Use the mode buttons to cycle menu choices and activate to confirm. Select Route from job, or Route to track for a station and track. Preview forward or rearward, then select Controls and Enable switching. Controls also offers pause, clear and exit. Switching stays armed when leaving the radio. Last status shows the previous result. The API provides no individual mode removal call, so disabling the mod leaves its existing mode inert until controller destruction.

Use JobsManager.currentJobs and native task destinations. All new tasks can already be InProgress. Only visit the first unfinished child of each Sequential task. Present parallel destinations separately, grouping duplicate tracks. Use exact native track references for jobs, including generic Passenger Jobs tracks. A selected task stays active until DV updates it. Arrival on the track alone cannot complete boarding, unloading or a warehouse action. A single next destination replans with the same locomotive, starting end and switching setting. Multiple new choices require selection again. If the next stage needs the other starting end, reopen Route from job and preview the other direction. Job completion, abandonment, locomotive change and invalid selections clear the route.

Verified against installed game types and CommsRadioAPI 1.0.3. Inspected Passenger Jobs 5.3.1 city and rural tasks and Circle Hauls 1.05.00 sequential haul and parallel warehouse tasks. Release build clean. 46 offline checks passed using simulated game, radio, jobs and traffic contracts. James's DV checks are pending. Check radio visibility after a save reload, preview and pause, a branching shunt, boarding and unloading at one passenger platform, and a Circle Haul return leg. Recheck the traffic holds below. Package only the mod DLL and Info.json.

## Routing foundation from 0.1.0

James wants standalone, driver-operated route setting and guidance. No train management or autopilot. Original net48 UMM project. The canonical HUD is dads-route-hud-public 0.6.0. Its selected-branch walker is useful for observations. Planning needs all legal exits and a separate state for each arrival direction. RouteSetter 1.0 uses a first-occurrence branch lookup which cannot distinguish both visits to a junction. Use the native track graph and exact branch selection here.

## First use and scope

In UMM, enter an exact logical track ID, choose the starting end of the last locomotive, then preview. Enable progressive switching explicitly. Pause stops further writes. Clear discards the plan. Already changed points keep their current alignment. A through journey ends on entering the destination track. Use a locomotive leading the train. Pushing can result in own vehicles holding the route.

The engine searches by distance on the loaded graph, including DoubleTrack branches. It skips turntables and named Abandoned and Derail- sections. It supports a reverse starting direction and loops, with no mid-route reversal planning, directional lane policy or train-clearance solver yet. The search runs synchronously once on request. Every half second it examines up to 800 m, with at most one regular switch change and a 35 m minimum margin. These are provisional engineering values. No signal or block ownership is requested or cancelled.

Reservations cause a hold, preserving the original plan. All adjacent branches are checked conservatively. Bogie tracks are an occupancy sample, not continuous train envelopes. DV Signals main heads facing the route with a stop or missing aspect hold switching. A stop that requires a point change to clear can require manual operation. All DV Signals reservations hold, including player reservations. Active integration failures cancel control. Unknown private reservations are invisible unless shared through a supported system. Future plugins can subscribe to Main.TrackRestriction and return null or a hold reason.

Read-only Main.RemainingRoute, Destination, Status and IsArmed are available for optional HUD consumption on the game thread. HUD display changes and guidance overlays are pending.

## Build and 0.1.0 verification history

Build with the x64 .NET SDK using dotnet build YetAnotherRouteSetter.csproj -c Release. Override GamePath as needed. Run dotnet run --project tests/Checks.csproj -c Release. Package only Info.json and YetAnotherRouteSetter.dll inside YetAnotherRouteSetter/.

Release compiled against installed DV and UMM with zero warnings or errors. 23 checks passed using production source and in-memory fixtures. Read metadata in DV Signals 1.1.3, DVDispatchATC 0.5.3 and the AI Traffic 0.3.0 download. AI Traffic uses SwitchController.IsSwitchLockedByAI and RailGraph.IsTrackReserved. The standalone AI Traffic folder was absent. Installed DoubleTrack 2.1.1 inspected. No installed mod files changed.

Awaiting James's gameplay testing. Verify preview leaves points alone, a conflicting NPC holds points until release, a red signal holds switching, a trailing junction aligns correctly, and pause/clear stop updates. Verify actual controller availability and latency on each layout. Game operation and traffic interoperability remain unverified.
