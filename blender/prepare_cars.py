"""Turns the delivered car models into the game's car models.

    blender -b --factory-startup --python blender/prepare_cars.py -- <models folder> <project> [CarId ...]

The models in <models folder> (one "<Car Name>.glb" each, wheels as separate
objects) come out as Assets/Models/Cars/<CarId>/<CarId>.glb in <project>, in
the shape the game expects (see CarBuilder.cs):

  * metres, Z up, the car facing +Y, the origin on the ground halfway between
    the axles;
  * the body resized to the real car the model resembles: its length, its
    width without mirrors and its height match that car's (each axis on its
    own, because the delivered proportions are only approximate);
  * the wheels kept round: scaled evenly, small enough to fit the resized
    arches, standing on the ground, named Wheel_FL, Wheel_FR, Wheel_RL and
    Wheel_RR with their origin at the hub; brake calipers likewise Caliper_*;
  * meshes thinned to a game budget and textures no larger than 2048 px.

A summary of every car (sizes before and after) is written next to each glb
as <CarId>.json.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

# id: (delivered file, real car, length, width without mirrors, height, wheelbase), metres
CARS = {
    "NukeHatch": ("Nuke Hatch", "MINI John Cooper Works GP (F56, 2020)", 3.874, 1.727, 1.412, 2.495),
    "LagoonRay": ("Lagoon Ray", "Chevrolet Corvette Sting Ray (C2, 1967)", 4.450, 1.768, 1.260, 2.489),
    "HarmattanT2": ("Harmattan T2", "Citroen SM (1970)", 4.893, 1.836, 1.324, 2.950),
    "IkoyiGT": ("Ikoyi GT", "LADA 2107", 4.145, 1.620, 1.440, 2.424),
    "SurulereTurbo": ("Surulere Turbo", "Plymouth Barracuda (1970)", 4.742, 1.902, 1.293, 2.743),
    "OkadaR9": ("Okada R9", "Aston Martin Vantage (2018)", 4.465, 1.942, 1.273, 2.704),
}

BODY_TRIS = 150_000
WHEEL_TRIS = 12_000
TEXTURE_MAX = 2048
CORNERS = {"Front_Left": "FL", "Front_Right": "FR", "Rear_Left": "RL", "Rear_Right": "RR"}


def world_points(obj):
    me = obj.data
    co = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    return co.reshape(-1, 3)


def bounds(obj):
    p = world_points(obj)
    return Vector(p.min(axis=0)), Vector(p.max(axis=0))


def triangles(obj):
    obj.data.calc_loop_triangles()
    return len(obj.data.loop_triangles)


def bake_transforms():
    """Every mesh ends up unparented, single-user, with its transform in its vertices."""
    for o in bpy.data.objects:
        if o.parent is not None:
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = mw
    for o in [o for o in bpy.data.objects if o.type != "MESH"]:
        bpy.data.objects.remove(o)
    for o in bpy.data.objects:
        if o.data.users > 1:
            o.data = o.data.copy()
        o.data.transform(o.matrix_world)
        o.matrix_world = Matrix.Identity(4)


def rename_parts():
    for o in bpy.data.objects:
        for long, short in CORNERS.items():
            for part in ("Wheel", "Caliper"):
                if o.name == f"{part}_{long}":
                    o.name = f"{part}_{short}"
                    o.data.name = o.name


def transform_all(m):
    for o in bpy.data.objects:
        o.data.transform(m)


def decimate(obj, budget):
    n = triangles(obj)
    if n <= budget:
        return n
    mod = obj.modifiers.new("Thin", "DECIMATE")
    mod.ratio = budget / n
    mod.use_collapse_triangulate = True
    bpy.context.view_layer.objects.active = obj
    with bpy.context.temp_override(object=obj, active_object=obj):
        bpy.ops.object.modifier_apply(modifier=mod.name)
    return triangles(obj)


def prepare(car_id, models, project):
    source_name, real_car, length, width, height, wheelbase = CARS[car_id]
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=os.path.join(models, source_name + ".glb"))
    bake_transforms()
    rename_parts()
    wheels = {c: bpy.data.objects[f"Wheel_{c}"] for c in CORNERS.values()}
    calipers = {c: bpy.data.objects.get(f"Caliper_{c}") for c in CORNERS.values()}
    centres = {c: sum(bounds(w), Vector()) / 2 for c, w in wheels.items()}

    # face +Y (a turn of 180 degrees keeps left on the left)
    if (centres["FL"].y + centres["FR"].y) < (centres["RL"].y + centres["RR"].y):
        transform_all(Matrix.Rotation(math.pi, 4, "Z"))
        centres = {c: sum(bounds(w), Vector()) / 2 for c, w in wheels.items()}
    # origin on the ground, halfway between the axles, on the centre line
    mid_y = (centres["FL"].y + centres["FR"].y + centres["RL"].y + centres["RR"].y) / 4
    ground = min(bounds(w)[0].z for w in wheels.values())
    body = bpy.data.objects["Body"]
    blo, bhi = bounds(body)
    transform_all(Matrix.Translation((-(blo.x + bhi.x) / 2, -mid_y, -ground)))
    centres = {c: sum(bounds(w), Vector()) / 2 for c, w in wheels.items()}

    # measure the body: length, width below the mirrors, height without the odd antenna tip
    p = world_points(body)
    model_h = float(np.percentile(p[:, 2], 99.9))
    model_l = float(p[:, 1].max() - p[:, 1].min())
    model_w = float(2 * np.abs(p[p[:, 2] < 0.6 * p[:, 2].max(), 0]).max())
    model_wb = (centres["FL"].y + centres["FR"].y - centres["RL"].y - centres["RR"].y) / 2
    sx, sy, sz = width / model_w, length / model_l, height / model_h
    s_wheel = min(sy, sz)

    radius = {}
    for c, w in wheels.items():
        lo, hi = bounds(w)
        r = max(hi.y - lo.y, hi.z - lo.z) / 2
        centre = centres[c]
        new_centre = Vector((centre.x * sx, centre.y * sy, r * s_wheel))
        m = Matrix.Translation(new_centre) @ Matrix.Scale(s_wheel, 4) @ Matrix.Translation(-centre)
        w.data.transform(Matrix.Translation(-new_centre) @ m)   # vertices relative to the hub
        w.location = new_centre
        cal = calipers[c]
        if cal is not None:
            cal.data.transform(Matrix.Translation(-new_centre) @ m)
            cal.location = new_centre
        radius[c] = r * s_wheel
    hub_parts = set(wheels.values()) | {c for c in calipers.values() if c is not None}
    for o in bpy.data.objects:
        if o not in hub_parts:   # body, wheel-well liners and anything else
            o.data.transform(Matrix.Diagonal((sx, sy, sz, 1.0)))

    tris = {}
    for o in bpy.data.objects:
        budget = WHEEL_TRIS if o in wheels.values() else BODY_TRIS
        before = triangles(o)
        tris[o.name] = (before, decimate(o, budget))

    for img in bpy.data.images:
        w, h = img.size
        if max(w, h) > TEXTURE_MAX:
            f = TEXTURE_MAX / max(w, h)
            img.scale(max(1, int(w * f)), max(1, int(h * f)))
            img.pack()

    out_dir = os.path.join(project, "Assets", "Models", "Cars", car_id)
    os.makedirs(out_dir, exist_ok=True)
    glb = os.path.join(out_dir, car_id + ".glb")
    bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", export_yup=True, export_apply=True,
                              export_image_format="JPEG", export_jpeg_quality=90,
                              export_cameras=False, export_lights=False)

    blo, bhi = bounds(body)
    p = world_points(body)
    final_w = float(2 * np.abs(p[p[:, 2] < 0.6 * p[:, 2].max(), 0]).max())
    fl, rl = wheels["FL"].location, wheels["RL"].location
    summary = {
        "id": car_id, "model": source_name, "real_car": real_car,
        "target": {"length": length, "width": width, "height": height, "wheelbase": wheelbase},
        "delivered": {"length": round(model_l, 3), "width": round(model_w, 3), "height": round(model_h, 3),
                      "wheelbase": round(model_wb, 3)},
        "scale": {"width": round(sx, 3), "length": round(sy, 3), "height": round(sz, 3), "wheels": round(s_wheel, 3)},
        "result": {"length": round(bhi.y - blo.y, 3), "width": round(final_w, 3),
                   "height": round(float(np.percentile(p[:, 2], 99.9)), 3),
                   "wheelbase": round(fl.y - rl.y, 3), "track_front": round(2 * abs(fl.x), 3),
                   "track_rear": round(2 * abs(rl.x), 3),
                   "wheel_diameter_front": round(2 * radius["FL"], 3), "wheel_diameter_rear": round(2 * radius["RL"], 3)},
        "triangles": {k: {"delivered": v[0], "game": v[1]} for k, v in tris.items()},
        "glb_mb": round(os.path.getsize(glb) / 2**20, 1),
    }
    with open(os.path.join(out_dir, car_id + ".json"), "w") as f:
        json.dump(summary, f, indent=2)
    print("PREPARED " + json.dumps(summary))


def main():
    args = sys.argv[sys.argv.index("--") + 1:]
    models, project = args[0], args[1]
    for car_id in args[2:] or list(CARS):
        prepare(car_id, models, project)


main()
