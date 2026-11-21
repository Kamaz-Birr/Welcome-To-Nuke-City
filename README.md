# Welcome to Nuke City

A car racing game: Gran Turismo (PSX) handling and structure, a smattering of
WipEout attitude, a clean realistic look on top of honest physics. Tracks come
from real Nigerian roads. **Unity 6 (6000.6.7f1), URP**, desktop first.

**Where it is now:** a title screen, three modes (a race against five AI
drivers, a time trial and free drive) and four circuits cut from a 57 km
network of real Lagos Island and Ikoyi roads, all built from OpenStreetMap,
with the city around them: the **Obalende Loop** (3.2 km), the **Marina Run**
(6.0 km), the **Island Loop** (6.7 km) and the **Lagos Island Grand Prix**
(16.4 km). One car so far, the *Nuke Hatch*, generated in Blender. The flat
tuning ground is still there for handling work.

This is the Unity fork of the Godot 4.7 version, ported to C# with its git
history kept. Everything the Godot game did, the Unity one does: the same car
physics and tuning, controls, HUD, minimap, street sectors, circuit and tests.
The Godot project stays where it was, unchanged, for reference.

## Run it

Open the folder in Unity 6000.6.7f1 (Unity Hub, or `unity open .` with Unity's
command-line tool) and press Play in one of:

- `Assets/Scenes/Menu.unity`: the title screen (the first scene in a build).
  Choose **Race**, **Time Trial** or **Free Drive**, then a circuit;
- `Assets/Scenes/LagosIsland.unity`: the race scene on its own, driving freely
  on the Grand Prix circuit (the menu loads it with the circuit and mode chosen);
- `Assets/Scenes/Testbed.unity`: the tuning ground.

The menus work with the mouse, the keys or a pad. UI Toolkit reads the
Input System's UI actions itself, from the project-wide actions in
`Assets/InputSystem_Actions.inputactions`, so keep that file. The scenes have
no EventSystem, on purpose: with one, keys and pad reach a menu only after a
mouse click on it.

**Nuke City > Build Windows Player** writes the game to `Builds/Windows`.
A built player also takes `--race`, `--time-trial`, `--circuit=ObalendeLoop`,
`--laps=2` and `--opponents=5` on its command line, to start straight in.

A race starts from a grid, two by two (single file on a narrow street), with
you at the back: five lights come on over three seconds, and go out. The AI
drivers race in the same car on the same physics. They hold a line, pass on
whichever side leaves room, back off behind a car where there isn't any, and
are spread in pace from pole to the back. Positions, gaps and the running
order are on screen; the results come up after the flag.

In the Editor the keyboard only reaches the game while the Game view has focus
(the Input System's default): if the car ignores the keys, click in the Game
view. A pad works either way.

The project enters Play mode without reloading scripts (Project Settings >
Editor > Enter Play Mode Settings), so it starts quickly, but statics keep
their values from one Play session to the next. Anything static that a session
changes is reset in a `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]`
method beside it (see `DrivingActions.ResetStatics`); new statics need the same.

A build runs exclusive fullscreen at the monitor's own resolution. **Alt+Enter**
switches to a window and back; the window first opens at the largest standard
16:9 size that fits (2560×1440 on a 4K screen) and comes back where you left
it. The HUD is laid out at 1280×720 and scales with the window's height, so it
keeps its proportions at any resolution.

| Keyboard | Xbox 360 pad | |
| --- | --- | --- |
| W / ↑ | RT (or A) | throttle |
| S / ↓ | LT (or X) | brake, in any gear; it never backs the car up |
| Q | LB | reverse: R goes in once the car is all but stopped (under 7 km/h), and the throttle takes it back to first the same way |
| A D / ← → | left stick | steer |
| Space | B | handbrake |
| R | Y | reset the car (on a circuit: back onto the road where you left it, facing the right way) |
| | right stick | look around |
| C | right stick click | look back |
| F1 | Back | tyre telemetry |
| Esc | Start | pause (resume, restart, quit to the menu) |
| Alt+Enter | | fullscreen / window |

### Controllers

Built and tested for a wired Xbox 360 pad on Windows, read through the Input
System; other XInput pads (Xbox One and Series) use the same layout.

- **Analog where it matters.** Triggers give partial throttle and brake. The
  stick steers through a curve (finer near the centre, full lock at the edge),
  with a rate limit standing in for turning a real wheel. Keys are ramped in
  instead, so the keyboard doesn't feel like a switch.
- **Rumble.** The heavy left motor carries locked wheels, landings and
  crashes. The light right motor carries wheelspin, sliding past the limit of
  grip, ABS working and the rev limiter. It stays quiet while you're on the
  keyboard or the window is in the background.
- **Prompts follow your hands.** The hint along the bottom shows pad buttons
  or keys, whichever you touched last. Plugging in or pulling out a pad shows
  a message, and pulling it out mid-corner lets go of the throttle.
- **Stick drift.** The steering deadzone is 0.15 (`Assets/Scripts/Input/DrivingActions.cs`,
  where every binding lives). Telemetry (F1 / Back) shows the raw stick next to
  what the car gets.

Start isn't bound yet; it's kept for a pause menu.

## How it fits together

```
Assets/Scripts/Vehicle/     tyre model, wheel, vehicle (suspension, engine, gearbox)
Assets/Scripts/Input/       the input actions, input shaping, pad tracking and rumble
Assets/Scripts/CameraRig/   chase camera
Assets/Scripts/Track/       builds a circuit from track data: road, barriers, barricades, boards, side roads, city
Assets/Scripts/Race/        lap and sector timer, autopilot, the circuit scene's script
Assets/Scripts/World/       the testbed, materials, mesh building, noise textures
Assets/Scripts/App/         fullscreen / window switching
Assets/UI/Hud/              the HUD (UI Toolkit): tachometer, telemetry, lap panel, splits, minimap
Assets/Shaders/             URP shaders for the generated surfaces (road, ground, buildings, boards, concrete)
Assets/Editor/              builds the car prefab and the scenes from code (menu: Nuke City)
Assets/Tests/PlayMode/      handling, controller, circuit, off-track and junction tests
Assets/Models/              the .glb files the Blender scripts export (imported with glTFast)
Assets/Tracks/LagosIsland/  network.json, route.json and the built track files
blender/                    the scripts that generate the car and props (the source of truth for their shapes)
tools/osm/                  OpenStreetMap download, road tracer, circuit picker, track builder
data/osm/                   the raw OSM download
```

The scenes, the car prefab and their materials are outputs: **Nuke City >
Build Car Prefab / Build Testbed Scene / Build Lagos Island Scene** make them
from `Assets/Editor/*.cs`, and **Apply Project Settings** sets the physics
layers (6 World, 7 Vehicles, 8 Props), the 120 Hz physics step and the window.
Change the code and re-run them rather than editing the scenes by hand.

The car's wheels are found by name (`Wheel_FL`, `Wheel_FR`, `Wheel_RL`,
`Wheel_RR`) in the imported model. Their positions and radius become the
suspension geometry, so moving a wheel in the Blender script moves it in the
physics too.

### Physics in one paragraph

Not Unity's `WheelCollider`. The car is a `Rigidbody` with four raycast wheels:
spring, damper, anti-roll bars and a rubber bump stop; a Pacejka "magic
formula" tyre with load sensitivity and combined slip; wheel spin integrated in
substeps so it stays stable at low speed; an engine with a torque curve, a
slipping launch clutch, a five-speed automatic and reverse; ABS and traction
control; drag, downforce and rolling resistance. PhysX runs it at 120 Hz. The
controls are read once a frame (in `Update`) and the physics uses them every
step.

### Looks in one paragraph

URP with physically based materials under a procedural sky, ACES tonemapping,
SSAO, bloom, exponential fog, and a 4096 px four-cascade sun shadow reaching
300 m. The car's paint, glass, headlights and taillights are clear-coated
(URP Complex Lit). Generated geometry (road, barriers, bridges, buildings,
ground) gets its detail from the game's own URP shaders, which share one pass
layout (`Assets/Shaders/Include`): asphalt grain and rubbered-in wheel tracks,
windows with sky in the glass and the occasional drawn blind, weathering on the
walls, and a murky lagoon with drifting ripples. Noise textures made at load
time supply the grain.

## Coordinates

Unity is left-handed with z north; the Godot version was right-handed with z
south. The track data files keep Godot's frame, and `Track.FromData` turns
every z round as it reads them, so the island isn't mirrored and left and right
of a road stay the same. Headings in the data turn the same way
(`Track.HeadingFromData`).

## Rebuild the car

```
"E:\Programs\Blender Foundation\Blender 5.3\blender.exe" --background --factory-startup --python blender/make_nuke_hatch.py -- --glb Assets/Models/NukeHatch/nuke_hatch.glb --blend blender/nuke_hatch.blend --preview blender/previews/nuke_hatch
```

Then **Nuke City > Build Car Prefab**. Edit the script, not the .blend: the
.blend is regenerated every time.

## Tests

The tests are Unity Test Framework play mode tests in
`Assets/Tests/PlayMode`. Run them from **Window > General > Test Runner**
(PlayMode), or from the command line with Unity's CLI while the project is
open:

```
unity command test run --mode playmode --async-tests true
unity command test status
```

Each test prints a table of every number it checks against the range it must
fall in; the table is the failure message when one fails.

**Handling** settles the car, launches it, brakes it, corners it gently and at
the limit, and backs it up. Run it after any change to `Assets/Scripts/Vehicle/`
or the car's tuning. Its ranges are the Godot version's, unchanged, and the
Unity car lands where the Godot one did:

| | |
| --- | --- |
| Spring load vs weight | 1.000 |
| Front weight | 55% |
| 0–100 km/h | 8.8 s |
| 100–0 km/h | 37 m, 1.07 g |
| Steady corner, 60 km/h | 0.62 g |
| Limit grip | 1.02 g |
| Creep at rest | 0.000 m |

**Controller** plugs in a fake pad (the Input System's test fixture) and checks
deadzones, the steering curve, every button, switching between keyboard and
pad, the look camera, each rumble source (and that the pad receives it), and
pulling the pad out with the throttle held.

**Circuit** drives a whole lap of Lagos Island on the autopilot, at 100 times
speed (about 10 s). It checks that the track matches the OSM route's length,
that the lap and every street's split count, and that the car never leaves the
ground, tips over or gets stuck. It then runs the car into the barriers, at
street level and on a viaduct, and checks it slides along them. The autopilot's
lap is about 9:56 (99 km/h average).

**Off track** throws the car over the barrier at street level and off the top
of a viaduct, far from the middle of the map, and checks it lands, stays down
(it rebounds well under a metre from a 12 m fall) and that reset puts it back on
the road. It drops the car below the ground and past its far edge, where the
circuit resets it by itself. It checks the streets, the minimap, the sector
times and their splits, and drives into a breakable barricade (the car goes
through) and a fixed one (it stops).

**Junctions** looks for holes where roads meet, which a car could drop through,
and for roads drawn over each other at the same height, which flicker. There
are no holes beside the circuit; fifteen known points remain beside the other
roads, in the interchanges' slip roads, and the test stops that number growing.

**Race** runs a race on the Obalende Loop: six cars from the grid, two laps,
your car driven by an AI driver too, at 20 times speed. It checks that the
lights hold every car still and then let them go, that every car finishes,
that none needs resetting more than once or tips over, that positions and laps
count and that the results come up. A race takes about 4 minutes of driving,
with the field 20 to 30 seconds apart at the flag.

## Screenshots and demo from a build

A built player takes these options:

```
WelcomeToNukeCity.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 --demo --shot=shot.png --shot-frame=200
```

On the circuit, `--at=<metres>` starts the car that far round the lap,
`--demo` hands it to the autopilot, `--aerial=<metres>` puts a fixed camera
that high over the island, and `--cam=x,y,z,tx,ty,tz` puts one anywhere,
looking at a point. On the testbed, `--demo` drives it down the straight and
`--showcase` parks it in front of a fixed camera.

## The Lagos Island circuit

**The roads.** Only the roads painted red on a map of Lagos Island and Ikoyi
exist in the game: 57 km of them, matched onto OpenStreetMap. That includes
every carriageway of every dual carriageway, and every slip road and cloverleaf
loop the paint covers. Each keeps its real width and height. All the other
painted roads can be driven too, and they have their own barriers.

**The circuit** is the longest, twistiest loop through those roads that a car
can drive: 16.4 km, clockwise. It passes each junction once, never crosses
itself at street level (it goes over itself once, on a flyover), uses one
carriageway of any road, and makes no turn sharper than a car can take. The
roads are closed for the race, so it runs against the one-way direction where
that makes it longer. From the line it goes along **New Marina Road**, over the
**Apongbon bridge** slip road, into the old town's market streets (5 m wide in
places), down **Old Marina Street**, through the **Tafawa Balewa Square**
zigzag, across the island on **Bamgbose Street**, up onto the **Ring Road** 12 m
over the lagoon shore, and back down New Marina Road to the line.

**Barriers** are low concrete dividers, 0.7 m high, so you can see over them,
but they stop the car up to 1.3 m, so it slides along them rather than riding
over. **Breakable barricades** (red and white water barriers, 39 of them) close
the other roads where they leave the circuit; a car smashes through and drives
on into the network. Every barricade stands clear of the circuit's road at its
own level; where a side road runs alongside the circuit without ever getting
clear of it, its row is cut short of the circuit's edge. **Fixed barricades** (concrete and a ROAD CLOSED board, 15)
close the roads for good where the paint stops: the bridges off the island,
Osborne, Ikoyi and Awolowo Roads, and the road south to Victoria Island.
**Arrow boards** stand on the outside of every corner.

**Bridges** are decks on pillars wherever OpenStreetMap has a bridge, and
wherever the circuit is raised over another road (a ramp's edge over a slip
road); elsewhere a raised stretch is an embankment, walled down to the ground.
No pillar stands on a road below it: the track builder moves each one along
until it is clear. Where the circuit crosses itself (the Ring Road flyover over
Third Axial Road), the builder looks at the circuit at each road's own height,
not at the deck overhead.

**The course map**, top right, shows the lap north-up: the circuit in blue, the
other roads in grey, the start/finish line in white, the car as a yellow arrow.

**Streets are the sectors.** The street the car is on lights up green on the
map and the lap readout names it; the lap runs along 35 streets. Each is timed
from where the car drives into it to where it drives out. The lap panel shows
the sector, your best on that street, and the **ideal lap** (every street's
best added up). A split card shows each street's time against its best, green
for a new best, red when slower. A street left down a side road, cut through a
barricade or reset partway shows NO TIME.

**The city** is only what OSM maps: about 18,700 buildings, the rail line on
its viaduct along the Marina, parks, pitches, the lagoon and creeks, and trees
where OSM puts them.

### Rebuild it

```
python tools/osm/fetch_osm.py data/osm/lagos_island.json --bbox 6.425 3.365 6.478 3.425
python tools/osm/trace_network.py <map screenshot> data/osm/lagos_island.json Assets/Tracks/LagosIsland/network.json
python tools/osm/road_network.py data/osm/lagos_island.json Assets/Tracks/LagosIsland/network.json - 300 0.15 --route=Assets/Tracks/LagosIsland/route.json
python tools/osm/build_track.py data/osm/lagos_island.json Assets/Tracks/LagosIsland
```

1. **`fetch_osm.py`** downloads OSM again; skip it to rebuild from the saved
   download.
2. **`trace_network.py`** finds the red paint on a map screenshot, fits it onto
   OSM's roads and writes `network.json`. The screenshot stays out of the
   project.
3. **`road_network.py`** searches the network for the circuit and writes
   `route.json`. The `0.15` lets the loop run against one-way roads at a 15 %
   penalty; leave it out to keep to legal directions (the best legal loop is
   12.3 km).
4. **`build_track.py`** writes `track.json`, `roads.json`, `scenery.json` and
   `ground.png`, which the Track component reads when the circuit loads.

**The shorter circuits** come from the same painted network.
`find_circuits.py` lists every loop in a length band under the same rules
(each junction once, every turn drivable), scores them for corners, climbs and
the variety of roads, and keeps a handful that overlap little, with a sheet of
small maps to choose from:

```
python tools/osm/find_circuits.py data/osm/lagos_island.json Assets/Tracks/LagosIsland/network.json --min-km=2.5 --max-km=8 --wrong-way=0.15 --count=6 --overlap=0.5 --preview=circuits.png --out=<folder>
```

To add one: copy its `circuit_N.route.json` to `Assets/Tracks/<Name>/route.json`
(set its `name`), copy `network.json` beside it, run `build_track.py` on that
folder, then **Nuke City > Build Circuit Catalog** (and give it a line in
`SceneBuilder.CircuitInfo`). The menu offers every circuit in the catalog.

## Real roads, not Google Maps

Google's terms don't allow extracting map geometry or 3D tiles into another
product, so tracks are built from OpenStreetMap (ODbL: free to use with
attribution, "© OpenStreetMap contributors"). The credit, with the
openstreetmap.org/copyright link, shows as a card for a few seconds when a
circuit loads, as OSM's guidelines allow for games. A credits screen should
carry it too once the game has menus.
