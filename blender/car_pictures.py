"""Renders the car select screen's pictures: each car three-quarters from the front, on a transparent background.

    blender -b --factory-startup --python blender/car_pictures.py -- <project>

Reads Assets/Models/Cars/<Id>/<Id>.glb (blender/prepare_cars.py) and writes Assets/UI/Menu/Cars/<Id>.png.
"""
import bpy, sys, os, math
from mathutils import Vector
project = sys.argv[sys.argv.index("--") + 1]
ids = ["NukeHatch", "LagoonRay", "HarmattanT2", "IkoyiGT", "SurulereTurbo", "OkadaR9"]
out_dir = os.path.join(project, "Assets", "UI", "Menu", "Cars")
os.makedirs(out_dir, exist_ok=True)
for cid in ids:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=os.path.join(project, "Assets/Models/Cars", cid, cid + ".glb"))
    sc = bpy.context.scene
    lo = Vector((1e9,) * 3); hi = Vector((-1e9,) * 3)
    for o in bpy.data.objects:
        if o.type != 'MESH': continue
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, w)); hi = Vector(map(max, hi, w))
    centre = (lo + hi) / 2; size = hi - lo
    # a soft floor that only catches shadow
    # rim light from behind, so dark paint still reads on the menu's dark panel
    rim = bpy.data.objects.new("Rim", bpy.data.lights.new("Rim", "AREA")); rim.data.energy = 2500; rim.data.size = 8
    rim.location = centre + Vector((-2, -size.y * 1.4, size.z * 3)); rim.rotation_euler = (rim.location - centre).to_track_quat('Z', 'Y').to_euler()
    sc.collection.objects.link(rim)
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN")); sun.data.energy = 4.0; sun.data.angle = 0.15
    sun.rotation_euler = (math.radians(50), 0, math.radians(140)); sc.collection.objects.link(sun)
    fill = bpy.data.objects.new("Fill", bpy.data.lights.new("Fill", "AREA")); fill.data.energy = 900; fill.data.size = 6
    fill.location = (-5, 4, 3); fill.rotation_euler = (math.radians(60), 0, math.radians(-130)); sc.collection.objects.link(fill)
    sc.world = bpy.data.worlds.new("W"); sc.world.color = (0.42, 0.44, 0.48)
    sc.render.engine = "BLENDER_EEVEE"; sc.eevee.taa_render_samples = 32
    sc.render.film_transparent = True
    sc.view_settings.view_transform = "AgX"
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam")); sc.collection.objects.link(cam); sc.camera = cam
    cam.data.lens = 50
    # three-quarter front view: the cars face +Y
    d = Vector((size.y * 0.95, size.y * 1.25, size.z * 1.1))
    cam.location = centre + d
    look = centre + Vector((0, 0, -size.z * 0.12))
    cam.rotation_euler = (look - cam.location).to_track_quat('-Z', 'Y').to_euler()
    sc.render.resolution_x, sc.render.resolution_y = 1200, 600
    sc.render.image_settings.file_format = "PNG"; sc.render.image_settings.color_mode = "RGBA"
    sc.render.filepath = os.path.join(out_dir, cid + ".png")
    bpy.ops.render.render(write_still=True)
    print("THUMB", cid)
