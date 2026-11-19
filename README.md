# Welcome to Nuke City

A car racing game: Gran Turismo (PSX) handling and structure, a smattering of
WipEout attitude, a clean realistic look on top of honest physics. Tracks come from
real Nigerian roads. Godot 4.7.2, desktop first.

**Where it is now:** one car, the *Nuke Hatch*, generated in Blender, and
one circuit: **Lagos Island**, 8.97 km of real roads built from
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
| S / ↓ | LT (or X) | brake; hold at a standstill to reverse |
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
src/ui/                      tachometer and telemetry
src/world/                   the testbed, and the circuit scene's script
src/track/                   builds a circuit from track data: road, barriers, bridges, city
src/race/                    lap timer, and the autopilot the lap test and --demo use
scenes/tracks/               the circuits
blender/make_props.py        palm, shade tree and street lamp (assets/props/)
tools/osm/                   OpenStreetMap download and track builder
data/osm/                    the raw OSM download (Godot ignores this folder)
data/tracks/lagos_island/    route.json (the chosen roads) and the built track files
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

The autopilot's lap is 3:56 (137 km/h average). It drives tidily, not
quickly.

The off-track test throws the car over the barrier at street level and off
the top of the viaduct, both far from the middle of the map. It checks that
the car lands on the ground and stays there, and that reset puts it back on
the road where it left, facing round the lap. It also drops the car below the
ground and past the far edge of it, where the circuit resets the car by
itself, and checks that the lap timer finds the car again after a reset:

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/off_track_test.tscn
```

The ground's collision is a grid of flat squares reaching 5 km past the map,
not a `WorldBoundaryShape3D`. Under Jolt a world boundary covers only a 2 km
square (`physics/jolt_physics_3d/limits/world_boundary_shape_size`), and most
of this circuit lies outside that.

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
`--demo` hands it to the autopilot, and `--aerial=<metres>` puts a fixed
camera that high over the island.

## The Lagos Island circuit

The route is the Lagos Island ring, run **anticlockwise**. It starts on New
Marina Road by the Marina/CMS ferry terminal, heading east, and passes:

- the National Museum at Onikan, then onto the Ring Road;
- the 1.5 km Ring Road viaduct along the lagoon, 12 m up;
- north past Obalende, then a single-lane slip road onto the northern
  Ring Road, heading west past the Oba's palace;
- Adeniji Adele Road into a hairpin at Ebute Ero;
- south down the Eko Bridge approach, then Apongbon Bridge, and back to the
  Marina.

| | |
| --- | --- |
| Length | 8.97 km (the OSM roads measure 8.98 km; smoothing the kinks where OSM ways meet takes off 0.1 %) |
| Width | 12.5 m on the three-lane motorway stretches, 8 m on two-lane roads, 5 m on the slip road |
| Bridges | 6 spans, at 6 m per OSM layer, ramps at 4.5 % or less |
| Tightest corner | the Ebute Ero hairpin, about 20 m radius |

Anticlockwise isn't a style choice. The slip road in the north-east is
mapped one-way in that direction, and following each dual carriageway's
legal side keeps the car on one consistent carriageway all the way round.

**One link is made up.** The route turns from Adeniji Adele Road straight
onto the southbound Eko Bridge approach at Ebute Ero. In reality the bridge
passes over that junction with no ramp, so the track joins them with a 32 m
link: that's the hairpin. Everything else is real, legally connected roads.

Widths come from each road's OSM lane count (3.5 m a lane plus shoulders).
Untagged roads get typical counts for their class: three lanes for
motorways, two for primary roads, one for a slip road. Lagos Island is
flat, so heights only come from bridges.

The city: 18,846 buildings at their OSM heights or a plausible guess (the
Marina towers are tagged, up to 160 m), every other road, the rail lines
(the Blue Line runs on its viaduct along the Marina), parks, pitches, the
lagoon, about 2,800 trees, and 214 street lamps.

### Rebuild it

```
python tools/osm/fetch_osm.py data/osm/lagos_island.json --bbox 6.425 3.365 6.478 3.425
python tools/osm/build_track.py data/osm/lagos_island.json data/tracks/lagos_island/route.json data/tracks/lagos_island
```

The first downloads OSM again; skip it to rebuild from the saved download.
The second writes `track.json` (the racing line), `scenery.json` (the
city) and `ground.png` (the ground map), which the game reads when the
circuit loads. That takes about a second. `route.json` is the route itself:
the matched centre line with the OSM way each point came from. It was
matched from a sketch of the route drawn on a map; only the OSM geometry
is kept.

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
