# Welcome to Nuke City

A car racing game: Gran Turismo (PSX) handling and structure, a smattering of
WipEout attitude, cartoon looks on top of honest physics. Tracks will come
from real Nigerian roads. Godot 4.7.2, desktop first.

**Where it is now:** one car, the *Nuke Hatch*, generated in Blender and
drivable on a flat tuning ground.

## Run it

Open the folder in Godot 4.7.2 and press Play. The main scene is
`scenes/testbed/testbed.tscn`.

| Keyboard | Gamepad | |
| --- | --- | --- |
| W / ↑ | RT or A | throttle |
| S / ↓ | LT or X | brake; hold at a standstill to reverse |
| A D / ← → | left stick | steer |
| Space | B | handbrake |
| R | Y | reset the car onto its wheels |
| F1 | Back | tire telemetry |

## How it fits together

```
blender/make_nuke_hatch.py   generates the car (the source of truth for its shape)
assets/cars/nuke_hatch/      the exported .glb Godot imports
cars/nuke_hatch/             the drivable car: body, collision, tuning numbers
src/vehicle/                 tire model, wheel, vehicle (suspension, engine, gearbox)
src/camera/                  chase camera
src/fx/                      toon materials and the screen-space outline pass
src/ui/                      tachometer and telemetry
src/world/                   the testbed and its ground shader
tests/                       headless handling test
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

Flat-shaded low-poly models, toon (stepped) diffuse and specular, and ink
outlines from a full-screen pass on the camera (`src/fx/outline.gdshader`)
that finds silhouettes and creases from depth and normals. Any opaque object
gets outlines without needing its own outline geometry.

## Rebuild the car

```
"E:\Programs\Blender Foundation\Blender 5.3\blender.exe" --background --factory-startup --python blender/make_nuke_hatch.py -- --glb assets/cars/nuke_hatch/nuke_hatch.glb --blend blender/nuke_hatch.blend --preview blender/previews/nuke_hatch
```

This writes the .glb Godot imports, a .blend you can open to look at it, and
front, rear and side preview renders. Edit the script, not the .blend. The
.blend is regenerated every time.

## Check the physics

```
"F:\Programs_\Godot\Godot_4.7\Godot_v4.7.2-stable_win64_console.exe" --headless --path . --fixed-fps 120 res://tests/handling_test.tscn
```

The test settles the car, launches it, brakes it, corners it gently and at
the limit, and backs it up, then checks each number against a plausible range.
It exits non-zero on failure. Run it after any change to `src/vehicle/` or
the car's tuning. Current results:

| | |
| --- | --- |
| Spring load vs weight | 0.999 |
| Front weight | 55% |
| 0–100 km/h | 8.8 s |
| 100–0 km/h | 37 m, 1.06 g |
| Steady corner, 60 km/h | 0.62 g |
| Limit grip | 1.02 g |
| Creep at rest | 0.000 m |

## Screenshots without opening the editor

```
Godot_v4.7.2-stable_win64_console.exe --path . --fixed-fps 60 -- --showcase --shot=shot.png --shot-frame=90
Godot_v4.7.2-stable_win64_console.exe --path . --fixed-fps 60 -- --demo --shot=shot.png --shot-frame=200
```

`--showcase` parks the car in front of a fixed camera; `--demo` lets it drive
itself down the straight.

## Real roads, not Google Maps

Google's terms don't allow extracting map geometry or 3D tiles into another
product, so tracks will be built from OpenStreetMap (ODbL: free to use with
attribution, "© OpenStreetMap contributors") plus Copernicus or SRTM
elevation. Google Street View stays useful as visual reference while we design.
