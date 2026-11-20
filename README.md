# Welcome to Nuke City

A car racing game: Gran Turismo (PSX) handling and structure, a smattering of
WipEout attitude, a clean realistic look on top of honest physics. Tracks come from
real Nigerian roads. Godot 4.7.2, desktop first.

**Where it is now:** one car, the *Nuke Hatch*, generated in Blender, and
one circuit: **Lagos Island**, 16.4 km of real streets threaded through a
57 km network of Lagos Island and Ikoyi roads, all built from
OpenStreetMap, with the city around it. The flat tuning ground is still
there for handling work.

## Run it

Open the folder in Godot 4.7.2 and press Play. The main scene is the
circuit, `scenes/tracks/lagos_island.tscn`; the tuning ground is
`scenes/testbed/testbed.tscn`.

It runs exclusive fullscreen at the monitor's own resolution: 3840×2160 on
a 4K screen. **Alt+Enter** switches to a window and back. The window first
opens at the largest standard 16:9 size that fits, which is 2560×1440 on a
4K screen. If you move or resize it, it comes back where you left it. The layout is designed at
1280×720 and scaled up, so the HUD keeps its proportions and stays sharp
at any resolution. The 3D view renders at the full native resolution. At
4K on a TITAN RTX, driving the Lagos Island circuit takes about 10.4 ms of
GPU time per frame (94 fps with vsync off), so it holds a solid 60 Hz. A
weaker GPU will want the screen-space effects and shadow size turned down
(see below). To start in a window
every time, set Project Settings > Display > Window > Size > Mode to Windowed.

| Keyboard | Xbox 360 pad | |
| --- | --- | --- |
| W / ↑ | RT (or A) | throttle |
| S / ↓ | LT (or X) | brake, in any gear; it never backs the car up |
| Q | LB | reverse: R goes in once the car is all but stopped (under 7 km/h), and the throttle takes it back to first the same way |
| A D / ← → | left stick | steer |
| Space | B | handbrake |
| R | Y | reset the car (on a circuit: back onto the road where you left it, facing the right way, even from the ground after going over a barrier) |
| | right stick | look around |
| C | right stick click | look back |
| F1 | Back | tire telemetry |
| Alt+Enter | | fullscreen / window |

### Controllers

Built and tested for a wired Xbox 360 pad on Windows. Godot reads it
through XInput as "XInput Controller" with a known mapping, so it works on
plugging in, with no setup. Other XInput pads (Xbox One and Series) use the
same layout.

- **Analog where it matters.** Triggers give partial throttle and brake.
  The stick steers through a curve (finer near the centre, full lock at
  the edge), with a rate limit standing in for turning a real wheel.
  Keys are ramped in instead, so the keyboard doesn't feel like a switch.
- **Rumble.** The heavy left motor carries locked wheels, landings and
  crashes. The light right motor carries wheelspin, sliding past the
  limit of grip, ABS working and the rev limiter. It stays quiet while
  you're on the keyboard or the window is in the background.
- **Prompts follow your hands.** The hint along the bottom shows pad
  buttons or keys, whichever you touched last. Plugging in or pulling out
  a pad shows a message, and pulling it out mid-corner lets go of the
  throttle.
- **Stick drift.** The steering deadzone is 0.15. If the car pulls to one
  side with your hands off, open telemetry (F1 / Back): the `pad` line
  shows the raw stick reading next to what the car gets. Raise the
  deadzone in Project Settings > Input Map if it reads above 0.15 at rest.

Start isn't bound yet; it's kept for a pause menu.

## How it fits together

```
blender/make_nuke_hatch.py   generates the car (the source of truth for its shape)
assets/cars/nuke_hatch/      the exported .glb Godot imports
cars/nuke_hatch/             the drivable car: body, collision, tuning numbers
src/vehicle/                 tire model, wheel, vehicle (suspension, engine, gearbox)
src/app/                     fullscreen / window switching (ScreenMode autoload)
src/camera/                  chase camera
src/input/                   pad tracking and rumble (Gamepad autoload), input shaping
src/fx/                      materials: the car's finishes by name, shared surface grain (Look)
src/ui/                      tachometer, telemetry, lap times and the course map
src/world/                   the testbed, and the circuit scene's script
src/track/                   builds a circuit from track data: road, barriers, barricades, arrow boards, side roads, city
src/race/                    lap timer, and the autopilot the lap test and --demo use
scenes/tracks/               the circuits
blender/make_props.py        palm and shade tree (assets/props/; its street lamp is no longer placed)
tools/osm/                   OpenStreetMap download, road tracer, circuit picker, track builder
data/osm/                    the raw OSM download (Godot ignores this folder)
data/tracks/lagos_island/    network.json (the painted roads), route.json (the circuit) and the built track files
tests/                       headless handling, controller, circuit and off-track tests
tools/                       one-off project setup scripts
```

The car's wheels are found by name (`Wheel_FL`, `Wheel_FR`, `Wheel_RL`,
`Wheel_RR`) in the imported model. Their positions and radius become the
suspension geometry, so moving a wheel in the Blender script moves it in the
physics too.

### Physics in one paragraph

Not Godot's `VehicleBody3D`. The car is a `RigidBody3D` with four raycast
wheels: spring, damper and anti-roll bars; a Pacejka "magic formula" tire with
load sensitivity and combined slip; wheel spin integrated in substeps so it
stays stable at low speed; an engine with a torque curve, a slipping launch
clutch, a five-speed automatic and reverse; ABS and traction control; drag,
downforce and rolling resistance. Jolt runs it at 120 Hz.

### Looks in one paragraph

Physically based materials under a physical sky (a clear, slightly hazy
Lagos afternoon, `scenes/environments/day.tres`), with ACES tonemapping,
screen-space ambient occlusion, indirect light and reflections, aerial-
perspective fog, and an 8192 px four-cascade sun shadow. Models are low-poly
but smooth-shaded with sharp creases, so the car's clear-coated paint
carries clean reflections. `Look.apply_car` gives the imported car its
paint, glass, chrome and rubber by material name. Generated geometry
(road, barriers, bridges, buildings, ground) gets its detail from shaders:
asphalt grain and rubbered-in wheel tracks, windows with sky in the glass
and the occasional drawn blind, weathering on the walls, and a murky lagoon
with drifting ripples. Noise textures made at load time supply the grain.
The costly settings live in Project Settings > Rendering (shadow size, SSAO
and SSIL quality, MSAA plus SMAA) and in the environment (SSR, SSIL).

## Rebuild the car

```
"E:\Programs\Blender Foundation\Blender 5.3\blender.exe" --background --factory-startup --python blender/make_nuke_hatch.py -- --glb assets/cars/nuke_hatch/nuke_hatch.glb --blend blender/nuke_hatch.blend --preview blender/previews/nuke_hatch
```

This writes the .glb Godot imports, a .blend you can open to look at it, and
front, rear and side preview renders. Edit the script, not the .blend. The
.blend is regenerated every time.

## Check the physics and the controls

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/handling_test.tscn
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/input_test.tscn
```

Both exit non-zero on failure.

The handling test settles the car, launches it, brakes it, corners it gently
and at the limit, and backs it up, then checks each number against a
plausible range. Run it after any change to `src/vehicle/` or the car's
tuning. Current results:

| | |
| --- | --- |
| Spring load vs weight | 0.999 |
| Front weight | 55% |
| 0–100 km/h | 8.8 s |
| 100–0 km/h | 37 m, 1.06 g |
| Steady corner, 60 km/h | 0.62 g |
| Limit grip | 1.02 g |
| Creep at rest | 0.000 m |

The circuit test drives a whole lap of Lagos Island on the autopilot. It
checks that the track matches the OSM route's length and that the lap
counts. It also checks that the car never brushes a barrier, leaves the
ground, tips over or gets stuck. Run it after changing the track data or
`src/track/`:

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/circuit_test.tscn
```

The autopilot's lap is about 10:00 (98 km/h average). It drives tidily, not
quickly, and touches a barrier now and then in the single-lane streets,
which are 5 m wide. The lap takes a few minutes to run, so it is worth
running in the background.

The off-track test throws the car over the barrier at street level and off
the top of a viaduct, both far from the middle of the map. It checks that
the car lands on the ground and stays there, and that reset puts it back on
the road where it left, facing round the lap. It also drops the car below the
ground and past the far edge of it, where the circuit resets the car by
itself, and checks that the lap timer finds the car again after a reset.
It carries the car round one street at set speeds to check the sector
times, the deltas against the best, and NO TIME for leaving the road or a
reset partway. Last, it drives into a breakable barricade at 50 km/h (the car goes through
and keeps going) and into a fixed one (it stops):

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/off_track_test.tscn
```

The ground's collision is a grid of flat squares reaching 5 km past the map,
not a `WorldBoundaryShape3D`. Under Jolt a world boundary covers only a 2 km
square (`physics/jolt_physics_3d/limits/world_boundary_shape_size`), and most
of this circuit lies outside that.

The junction test looks for holes where roads meet, which a car could
drop through. It also looks for roads drawn over each other at the same
height, which flicker. At every opening in the circuit's barrier, and along
every edge of the other roads with no barrier, it walks out a step at a
time, looking straight down, until a barrier stops it.

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/junction_test.tscn
```

There are no holes beside the circuit. Sixteen known points remain beside
the other roads, all off the circuit behind its barricades, in the
interchanges' slip roads at Ikoyi, Awolowo Road, Onikan, Eko Bridge and
Third Axial Road. The test stops that number growing. It also counts, but
doesn't fail on, steps of up to 1.5 m down onto another road. These are
where OSM maps two roads overlapping at different heights, such as the two
carriageways of a ramp.

The controller test plugs in a fake Xbox 360 pad and checks deadzones,
the steering curve, every button, switching between keyboard and pad,
the look camera, each rumble source, and pulling the pad out with the
throttle held. Run it after touching `src/input/`, the input map, or the
camera.

## Screenshots without opening the editor

```
Godot_v4.7.2-stable_win64_console.exe --path . --fixed-fps 60 -- --showcase --window=1280x720 --shot=shot.png --shot-frame=90
Godot_v4.7.2-stable_win64_console.exe --path . --fixed-fps 60 -- --demo --window=1280x720 --shot=shot.png --shot-frame=200
```

Leave out `--window=1280x720` for a fullscreen 4K shot. (Godot's own
`--windowed` and `--resolution` flags don't override exclusive fullscreen,
so the testbed has its own option.)

`--showcase` parks the car in front of a fixed camera; `--demo` lets it drive
itself down the straight. Those two are for the testbed. The circuit is the
main scene, so give its path to get the circuit:

```
Godot_v4.7.2-stable_win64_console.exe --path . --fixed-fps 60 res://scenes/tracks/lagos_island.tscn -- --window=1280x720 --at=2000 --shot=shot.png --shot-frame=100
```

On the circuit, `--at=<metres>` starts the car that far round the lap,
`--demo` hands it to the autopilot, `--aerial=<metres>` puts a fixed
camera that high over the island, and `--cam=x,y,z,tx,ty,tz` puts one
anywhere, looking at a point.

## The Lagos Island circuit

**The roads.** Only the roads painted red on a map of Lagos Island and
Ikoyi exist in the game: 57 km of them, matched onto OpenStreetMap. That
includes every carriageway of every dual carriageway, and every slip road
and cloverleaf loop the paint covers. Each keeps its real width and height.
Streets that weren't painted aren't built, so the ground runs between the
buildings there. All the other painted roads can be driven too, and they
have their own barriers.

**The circuit** is the longest, twistiest loop through those roads that a
car can drive: 16.4 km, clockwise. The search tried every loop and kept
the best one that:

- passes each junction only once;
- never crosses itself at street level (it goes over itself once, on a
  flyover);
- uses only one carriageway of any road;
- makes no turn sharper than a car can take.

Corners and climbs count for extra, not just length. The roads are closed
for the race, so the loop runs against the one-way direction where that
makes it longer (7 km of it). From the line it goes:

- along **New Marina Road** and round the Marina Roundabout, up Adeniji
  Adele Road and over the **Apongbon bridge** slip road, 6 m up;
- into the old town: Broad Street, Issa Williams Street, then **Balogun
  and Martin Streets** through the markets, 5 m wide in places;
- down **Old Marina Street** (1.6 km), into the **Campbell Street and
  Tafawa Balewa Square zigzag**, and round Onikan onto Awolowo Road;
- King George V Road, Igbosere Road and Simpson Street, then
  **Bamgbose Street** cutting diagonally across the island for 1.2 km;
- Nnamdi Azikiwe Street and **Idumagbo Avenue**, then round a cloverleaf
  loop and up onto the **Ring Road**, 12 m over the lagoon shore;
- through the slip roads at Obalende, and back down the Ring Road and New
  Marina Road to the line.

| | |
| --- | --- |
| Length | 16.43 km (the OSM roads measure 16.68 km; rounding off the corners at junctions takes off 1.5 %) |
| Width | 12.5 m on the three-lane stretches, 5 m in the market streets. It widens to 8 to 9 m in the tightest corners, which are junctions on the ground |
| Bridges | 4 spans, at 6 m per OSM layer. Ramps are graded at 4.5 % on the OSM roads; the steepest on the circuit is 6 %, where the corners are rounded off |
| Tightest corner | about 11 m radius (bends that came out tighter, cutting through a junction, are eased to 12 m) |
| Junction corners | 14, plus a cloverleaf loop and the slip roads |

**Barriers.** The barriers along every road are low concrete dividers,
0.7 m high, so you can see over them. They still stop the car up to
1.3 m, so it slides along them rather than riding over.

**Where roads meet**, `build_track.py` joins them like this:
- **Side roads under the circuit.** A road that leaves the circuit carries
  on under it for as long as any of its width still reaches past the
  circuit's edge. A road peeling off at a shallow angle has its centre
  inside the circuit for a long way. Cut at the centre, its far side used
  to leave a wedge-shaped hole down to the ground.
- **Road ends.** An end under the circuit, or at a junction with other
  roads, runs on past its node by half its width, so there's no square edge
  with open corners either side.
- **Circuit barriers.** The circuit's barrier opens only where the other
  road's surface carries on, level with the circuit, for a metre or more
  past it.
- **Side-road barriers.** A side road's barrier is left out only where it
  would stand on the circuit or in another road's lanes, or where another
  road carries on past its edge.
- **Layers.** Other roads that overlap each other are drawn in layers, each
  1.2 cm below the one on top and all under the circuit. Two roads at the
  same height no longer fight over which one is in front.

**Breakable barricades.** Where another painted road leaves the circuit,
the barrier opens and a row of red and white plastic water barriers closes
the road. A car can smash through them and drive on into the network. The
circuit has 40 of these.

**Fixed barricades.** Where the paint stops, concrete blocks and a ROAD
CLOSED board close the road for good, and nothing gets past them. There
are 15, at:

- the bridges off the island: Eko Bridge, Carter Bridge and Third Mainland
  Bridge;
- Osborne Road, Ikoyi Road and Awolowo Road;
- the road south to Victoria Island.

**The course map**, top right, shows the whole lap north-up: the circuit
in blue, the other painted roads in grey, the start/finish line in white,
and the car as a yellow arrow pointing the way it's heading. It follows the
car onto the side roads too, and waits at the map's edge if the car goes
off it.

**Streets are the sectors.** The street the car is on lights up green on
the map, end to end, and the lap readout names it. The lap runs along 35
streets. Its first and last stretches are both New Marina Road, so that one
counts as a single street running over the start/finish line. A named bit
of road under 25 m long is part of a junction, not a street of its own, so
it counts as part of the street before it. A street the lap uses twice, like
Ring Road, lights up only on the stretch the car is on.

Each street is timed, from where the car drives into it to where it drives
out into the next. The lap panel, top left, shows:
- which sector you're on (1 to 35, from the start/finish line);
- your best time on that street;
- the **ideal lap**: every street's best added up, once each street has one.

When a street ends, a split card under the panel shows its time and how far
it was off that street's best. It's green for a new best, red when slower.

A street only gets a time if the car drives in at its start, stays on the
circuit the whole way and isn't reset. A street left down a side road, cut
through a barricade or reset partway shows NO TIME. The street the grid is on
shows nothing on the first lap, because the car joins it partway.

**Arrow boards** stand on the outside of every corner, red with white
chevrons, facing the cars coming in and pointing the way the road turns.
One standing in an opening is part of the barricade and goes flying with
it.

**The city** is only what OSM maps:

- about 18,700 buildings, at their OSM heights or a plausible guess (the
  Marina towers are tagged, up to 160 m);
- the rail line (the Blue Line runs on its viaduct along the Marina);
- parks, pitches, the lagoon and creeks;
- trees where OSM puts them: single trees, woodland and scrub.

There are no made-up palms or street lamps any more. Lagos Island is
flat, so heights only come from bridges.

### Rebuild it

```
python tools/osm/fetch_osm.py data/osm/lagos_island.json --bbox 6.425 3.365 6.478 3.425
python tools/osm/trace_network.py <map screenshot> data/osm/lagos_island.json data/tracks/lagos_island/network.json
python tools/osm/road_network.py data/osm/lagos_island.json data/tracks/lagos_island/network.json - 300 0.15 --route=data/tracks/lagos_island/route.json
python tools/osm/build_track.py data/osm/lagos_island.json data/tracks/lagos_island
```

1. **`fetch_osm.py`** downloads OSM again; skip it to rebuild from the
   saved download.
2. **`trace_network.py`** finds the red paint on a map screenshot and fits
   the screenshot onto OSM's roads, to about 4 m. It then picks out every
   OSM road the paint runs along, carriageway by carriageway, and writes
   `network.json`: OSM way ids and the stretch of each that is painted.
   Only that goes in the project; the screenshot stays out of it. Give it
   an overlay path as a fourth argument to see what it picked.
3. **`road_network.py`** searches the network for the circuit, in about a
   minute, and writes `route.json`. The `0.15` lets the loop run against
   one-way roads at a 15 % penalty. Leave it out to keep to legal
   directions; the best legal loop is 12.3 km.
4. **`build_track.py`** writes the files the game reads when the circuit
   loads, in about ten seconds:
   - `track.json`: the racing line, its barriers and arrow boards;
   - `roads.json`: the other painted roads and the barricades;
   - `scenery.json`: buildings, rail, pillars and trees;
   - `ground.png`: the ground map.

The game reads the `.json` files directly, so an export preset must
include `*.json` in its non-resource export filter.

## Real roads, not Google Maps

Google's terms don't allow extracting map geometry or 3D tiles into another
product, so tracks are built from OpenStreetMap (ODbL: free to use with
attribution, "© OpenStreetMap contributors"). The credit, with the
openstreetmap.org/copyright link, shows as a card for a few seconds when a
circuit loads, as OSM's guidelines allow for games. A credits screen should
carry it too once the game has menus.
Copernicus or SRTM elevation can be added for hillier places; Lagos Island
doesn't need it. Cesium was considered and set aside for now. Its useful
layers are either the same OSM buildings, or Google's photoreal tiles,
which bring Google's terms back. It also
has no official Godot plugin. A drivable road needs OSM centre lines
either way. Google Street View stays useful as visual reference.
