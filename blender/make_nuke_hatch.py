"""Generate the Nuke Hatch: a cartoony low-poly hatchback for Welcome to Nuke City.

Run headless from the project root:

    blender --background --factory-startup --python blender/make_nuke_hatch.py -- \
        --glb Assets/Models/NukeHatch/nuke_hatch.glb \
        --blend blender/nuke_hatch.blend \
        --preview blender/previews/nuke_hatch

This script is the source of truth for the car. The .blend it saves is a
convenience for looking at the result; edits made there are lost the next
time the script runs.

Conventions the game relies on:
  * metres, Z up, the car faces +Y. Blender's glTF exporter turns that into
    glTF's Y up with the nose on -Z. Unity's glTFast importer mirrors X, so
    the imported model faces -Z, and the car prefab turns it round
    (Assets/Editor/CarBuilder.cs).
  * the origin is on the ground, centred between the axles.
  * wheels are separate objects named Wheel_FL, Wheel_FR, Wheel_RL, Wheel_RR,
    placed at their resting positions. The game reads their positions and
    radius to build the suspension, so move wheels here, not in Unity.
  * materials are named (Paint, Glass, Chrome, Rim, Tire, Trim, Headlight,
    Taillight); CarBuilder makes the car's URP materials from them by name.
"""

import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

# --------------------------------------------------------------------------
# Dimensions (metres)
# --------------------------------------------------------------------------

WHEEL_RADIUS = 0.33
WHEEL_WIDTH = 0.24
WHEEL_X = 0.78            # half track: wheel centre to car centre line
FRONT_AXLE_Y = 1.22
REAR_AXLE_Y = -1.23

BODY_HALF_WIDTH = 0.83
BODY_BOTTOM = 0.36
ARCH_RADIUS = 0.42

CABIN_BASE_Z = 1.00     # just above the waist line, so the glass doesn't slice through the body's bevels
CABIN_ROOF_Z = 1.43
CABIN_HALF_WIDTH_BASE = 0.76
CABIN_HALF_WIDTH_ROOF = 0.60

NUMBER = "234"            # Nigeria's dialling code, on the door roundels

# --------------------------------------------------------------------------
# Materials
# --------------------------------------------------------------------------


def srgb(hex_color):
    """'#RRGGBB' in sRGB -> linear RGBA, which is what Principled BSDF expects."""
    h = hex_color.lstrip("#")
    out = []
    for i in (0, 2, 4):
        c = int(h[i:i + 2], 16) / 255.0
        out.append(c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4)
    return (out[0], out[1], out[2], 1.0)


MATERIAL_SPECS = [
    # name,       base,      rough, metal, emission,  strength
    ("Paint",     "#F2B200", 0.30, 0.0, None,      0.0),   # Lagos taxi yellow; Godot adds clearcoat
    ("Trim",      "#18181B", 0.55, 0.0, None,      0.0),   # textured black plastic
    ("Glass",     "#0E141B", 0.03, 0.0, None,      0.0),
    ("Tire",      "#151515", 0.92, 0.0, None,      0.0),
    ("Rim",       "#C9CACE", 0.28, 0.85, None,     0.0),
    ("Chrome",    "#E6E7EB", 0.08, 1.0, None,      0.0),
    ("Headlight", "#FFF6D8", 0.10, 0.0, "#FFF0C0", 2.0),
    ("Taillight", "#C01010", 0.15, 0.0, "#FF2020", 1.5),
    ("Decal",     "#F4F1E8", 0.45, 0.0, None,      0.0),
]
M = {spec[0]: i for i, spec in enumerate(MATERIAL_SPECS)}
MATERIALS = []


def principled(mat):
    """Return the material's Principled BSDF, creating the node tree if needed."""
    try:
        mat.use_nodes = True  # deprecated in Blender 5.x, where nodes are always on
    except (AttributeError, TypeError):
        pass
    tree = mat.node_tree
    bsdf = next((n for n in tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        bsdf = tree.nodes.new("ShaderNodeBsdfPrincipled")
        out = next((n for n in tree.nodes if n.type == "OUTPUT_MATERIAL"), None)
        if out is None:
            out = tree.nodes.new("ShaderNodeOutputMaterial")
        tree.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return bsdf


def make_materials():
    for name, base, rough, metal, emission, strength in MATERIAL_SPECS:
        mat = bpy.data.materials.new(name)
        bsdf = principled(mat)
        bsdf.inputs["Base Color"].default_value = srgb(base)
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Metallic"].default_value = metal
        if emission:
            bsdf.inputs["Emission Color"].default_value = srgb(emission)
            bsdf.inputs["Emission Strength"].default_value = strength
        mat.diffuse_color = srgb(base)  # what the Workbench preview shows
        MATERIALS.append(mat)


# --------------------------------------------------------------------------
# bmesh building blocks
# --------------------------------------------------------------------------


def tag(faces, mat):
    for f in faces:
        f.material_index = mat


def faces_of(verts):
    return {f for v in verts for f in v.link_faces}


def box(bm, center, size, mat):
    verts = bmesh.ops.create_cube(bm, size=1.0)["verts"]
    c, s = Vector(center), Vector(size)
    for v in verts:
        v.co = Vector((c.x + v.co.x * s.x, c.y + v.co.y * s.y, c.z + v.co.z * s.z))
    tag(faces_of(verts), mat)


def cylinder(bm, center, radius, depth, axis, mat, segments=16):
    verts = bmesh.ops.create_cone(
        bm, cap_ends=True, cap_tris=False, segments=segments,
        radius1=radius, radius2=radius, depth=depth)["verts"]
    rot = {
        "X": Matrix.Rotation(math.pi / 2, 3, "Y"),
        "Y": Matrix.Rotation(math.pi / 2, 3, "X"),
        "Z": Matrix.Identity(3),
    }[axis]
    for v in verts:
        v.co = rot @ v.co + Vector(center)
    tag(faces_of(verts), mat)


def beam(bm, p0, p1, width, mat):
    """Square-section bar from p0 to p1. Used for window pillars."""
    p0, p1 = Vector(p0), Vector(p1)
    d = (p1 - p0).normalized()
    side = d.cross(Vector((0, 0, 1)))
    if side.length < 1e-4:
        side = d.cross(Vector((1, 0, 0)))
    side.normalize()
    up = side.cross(d).normalized()
    ring = ((-1, -1), (1, -1), (1, 1), (-1, 1))
    a = [bm.verts.new(p0 + side * (sx * width / 2) + up * (sz * width / 2)) for sx, sz in ring]
    b = [bm.verts.new(p1 + side * (sx * width / 2) + up * (sz * width / 2)) for sx, sz in ring]
    faces = [bm.faces.new(a[::-1]), bm.faces.new(b)]
    for i in range(4):
        j = (i + 1) % 4
        faces.append(bm.faces.new((a[i], a[j], b[j], b[i])))
    tag(faces, mat)


def extrude_profile(bm, points, half_width_at):
    """Extrude a side profile [(y, z), ...] across the car's width.

    half_width_at(z) gives the half width at height z, so a cabin can lean
    inward toward the roof. Returns [left cap, right cap, quad 0..n-1], where
    quad i joins profile points i and i+1.
    """
    left = [bm.verts.new((-half_width_at(z), y, z)) for y, z in points]
    right = [bm.verts.new((half_width_at(z), y, z)) for y, z in points]
    faces = [bm.faces.new(left[::-1]), bm.faces.new(right)]
    n = len(points)
    for i in range(n):
        j = (i + 1) % n
        faces.append(bm.faces.new((left[i], left[j], right[j], right[i])))
    return faces


def arch_points(cy, cz, radius, bottom, segments=10):
    """Points over a wheel arch, rear side to front side, starting and ending on `bottom`."""
    t0 = math.asin(max(-1.0, min(1.0, (bottom - cz) / radius)))
    pts = []
    for i in range(segments + 1):
        a = math.pi - t0 - (math.pi - 2 * t0) * i / segments
        pts.append((cy + radius * math.cos(a), cz + radius * math.sin(a)))
    return pts


def arch_flare(bm, cy, cz, r_in, r_out, x0, x1, bottom, mat, segments=10):
    """A thick half ring over a wheel, between x0 and x1."""
    t0 = math.asin(max(-1.0, min(1.0, (bottom - cz) / r_out)))
    rings = []
    for i in range(segments + 1):
        a = math.pi - t0 - (math.pi - 2 * t0) * i / segments
        ca, sa = math.cos(a), math.sin(a)
        rings.append([
            bm.verts.new((x0, cy + r_in * ca, cz + r_in * sa)),
            bm.verts.new((x0, cy + r_out * ca, cz + r_out * sa)),
            bm.verts.new((x1, cy + r_out * ca, cz + r_out * sa)),
            bm.verts.new((x1, cy + r_in * ca, cz + r_in * sa)),
        ])
    faces = [bm.faces.new(rings[0]), bm.faces.new(rings[-1][::-1])]
    for i in range(segments):
        a, b = rings[i], rings[i + 1]
        for k in range(4):
            m = (k + 1) % 4
            faces.append(bm.faces.new((a[k], b[k], b[m], a[m])))
    tag(faces, mat)


# --------------------------------------------------------------------------
# Car parts
# --------------------------------------------------------------------------


def cabin_half_width(z):
    t = (z - CABIN_BASE_Z) / (CABIN_ROOF_Z - CABIN_BASE_Z)
    return CABIN_HALF_WIDTH_BASE + (CABIN_HALF_WIDTH_ROOF - CABIN_HALF_WIDTH_BASE) * t


def build_lower_body(bm):
    bottom = (
        [(-1.84, BODY_BOTTOM)]
        + arch_points(REAR_AXLE_Y, WHEEL_RADIUS, ARCH_RADIUS, BODY_BOTTOM)
        + arch_points(FRONT_AXLE_Y, WHEEL_RADIUS, ARCH_RADIUS, BODY_BOTTOM)
        + [(1.94, BODY_BOTTOM)]
    )
    top = [
        (2.03, 0.47), (2.05, 0.74),      # nose
        (1.92, 0.87), (0.80, 0.99),      # bonnet up to the windscreen
        (-1.72, 1.03), (-1.90, 0.97),    # waist line to the tail
        (-1.93, 0.50),                   # tail face
    ]
    tag(extrude_profile(bm, bottom + top, lambda z: BODY_HALF_WIDTH), M["Paint"])


def build_cabin(bm):
    profile = [(0.80, CABIN_BASE_Z), (-0.02, CABIN_ROOF_Z), (-1.46, CABIN_ROOF_Z), (-1.72, 1.04)]
    left, right, screen, roof, rear_glass, base = extrude_profile(bm, profile, cabin_half_width)
    tag((left, right, screen, rear_glass, base), M["Glass"])
    tag((roof,), M["Paint"])


def build_pillars(bm):
    w = 0.07
    hw = cabin_half_width
    for s in (-1, 1):
        a_low = (s * hw(CABIN_BASE_Z), 0.80, CABIN_BASE_Z)
        a_top = (s * hw(CABIN_ROOF_Z), -0.02, CABIN_ROOF_Z)
        c_top = (s * hw(CABIN_ROOF_Z), -1.46, CABIN_ROOF_Z)
        c_low = (s * hw(1.04), -1.72, 1.04)
        beam(bm, a_low, a_top, w, M["Paint"])                       # A pillar
        beam(bm, a_top, c_top, w, M["Paint"])                       # roof rail
        beam(bm, c_top, c_low, w, M["Paint"])                       # C pillar
        beam(bm, (s * hw(1.01), -0.62, 1.01),                       # B pillar
             (s * hw(CABIN_ROOF_Z), -0.62, CABIN_ROOF_Z), w, M["Paint"])


def build_trim(bm):
    box(bm, (0, 2.00, 0.45), (1.72, 0.18, 0.22), M["Trim"])          # front bumper
    box(bm, (0, -1.92, 0.46), (1.72, 0.18, 0.22), M["Trim"])         # rear bumper
    for s in (-1, 1):
        box(bm, (s * 0.84, 0.0, 0.40), (0.06, 1.55, 0.10), M["Trim"])  # side skirts
    box(bm, (0, 1.25, 0.955), (0.46, 0.55, 0.11), M["Trim"])         # bonnet scoop
    box(bm, (0, 2.045, 0.62), (0.62, 0.03, 0.16), M["Trim"])         # grille
    for axle in (FRONT_AXLE_Y, REAR_AXLE_Y):
        box(bm, (0, axle, 0.56), (1.28, 0.80, 0.40), M["Trim"])      # wheel wells
        for s in (-1, 1):
            x0, x1 = sorted((s * 0.80, s * 0.90))
            arch_flare(bm, axle, WHEEL_RADIUS, ARCH_RADIUS, ARCH_RADIUS + 0.08,
                       x0, x1, BODY_BOTTOM + 0.01, M["Trim"])


def build_details(bm):
    for s in (-1, 1):
        cylinder(bm, (s * 0.56, 2.055, 0.64), 0.11, 0.04, "Y", M["Headlight"])
        box(bm, (s * 0.60, -1.92, 0.84), (0.30, 0.04, 0.13), M["Taillight"])
        cylinder(bm, (s * 0.835, -0.30, 0.70), 0.20, 0.02, "X", M["Decal"], segments=20)
    cylinder(bm, (0.48, -1.98, 0.32), 0.045, 0.18, "Y", M["Chrome"], segments=12)  # exhaust
    box(bm, (0, -1.62, 1.47), (1.30, 0.34, 0.05), M["Paint"])        # roof spoiler
    for s in (-1, 1):
        box(bm, (s * 0.45, -1.60, 1.44), (0.05, 0.12, 0.05), M["Trim"])


def build_tire(bm):
    cylinder(bm, (0, 0, 0), WHEEL_RADIUS, WHEEL_WIDTH, "X", M["Tire"], segments=18)


def build_rim(bm):
    cylinder(bm, (0, 0, 0), 0.21, WHEEL_WIDTH + 0.02, "X", M["Rim"], segments=18)
    cylinder(bm, (WHEEL_WIDTH / 2 + 0.015, 0, 0), 0.075, 0.02, "X", M["Chrome"], segments=12)


# --------------------------------------------------------------------------
# Object plumbing
# --------------------------------------------------------------------------


def link(obj):
    bpy.context.scene.collection.objects.link(obj)
    return obj


def new_mesh(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for mat in MATERIALS:
        me.materials.append(mat)
    return me


def part(name, build, bevel=None):
    bm = bmesh.new()
    build(bm)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    obj = link(bpy.data.objects.new(name, new_mesh(name, bm)))
    if bevel:
        mod = obj.modifiers.new("Bevel", "BEVEL")
        mod.width = bevel
        mod.segments = 2
        mod.limit_method = "ANGLE"
        mod.angle_limit = math.radians(40)
    return obj


def number_text(side):
    """The door number as a font object, standing on the roundel, readable from outside."""
    curve = bpy.data.curves.new("Number", "FONT")
    curve.body = NUMBER
    curve.size = 0.16
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.extrude = 0.004
    obj = link(bpy.data.objects.new("Number", curve))
    # Text lies in its local XY plane facing +Z. Stand it on the door so it
    # faces outward and reads front-to-back the way a viewer on that side sees it.
    if side > 0:
        cols = (Vector((0, 1, 0)), Vector((0, 0, 1)), Vector((1, 0, 0)))
    else:
        cols = (Vector((0, -1, 0)), Vector((0, 0, 1)), Vector((-1, 0, 0)))
    rot = Matrix((cols[0], cols[1], cols[2])).transposed().to_4x4()
    obj.matrix_world = Matrix.Translation((side * 0.848, -0.30, 0.70)) @ rot
    return obj


def bake(obj, force_material=None):
    """Mesh copy of obj with modifiers applied and transform baked in."""
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(obj.evaluated_get(dg), depsgraph=dg)
    me.transform(obj.matrix_world)
    if force_material is not None:
        for poly in me.polygons:
            poly.material_index = force_material
    return me


def merge(name, objects, force=None):
    force = force or {}
    bm = bmesh.new()
    for obj in objects:
        bm.from_mesh(bake(obj, force.get(obj.name)))
    for obj in objects:
        bpy.data.objects.remove(obj)
    me = new_mesh(name, bm)
    # Smooth shading with the creases kept sharp: the bevels then carry clean,
    # continuous reflections across the paint instead of faceting.
    for poly in me.polygons:
        poly.use_smooth = True
    try:
        me.set_sharp_from_angle(angle=math.radians(32))
    except AttributeError:
        pass
    return me


# --------------------------------------------------------------------------
# Preview render
# --------------------------------------------------------------------------


def preview(path_stem):
    scene = bpy.context.scene
    ground = link(bpy.data.objects.new("PreviewGround", bpy.data.meshes.new("PreviewGround")))
    bm = bmesh.new()
    bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=12.0)
    bm.to_mesh(ground.data)
    bm.free()

    world = bpy.data.worlds.new("Preview")
    world.color = (0.55, 0.62, 0.70)
    scene.world = world
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    shading = scene.display.shading
    shading.light = "STUDIO"
    shading.color_type = "MATERIAL"
    shading.show_shadows = True
    shading.show_cavity = True
    shading.cavity_type = "BOTH"

    cam = link(bpy.data.objects.new("PreviewCamera", bpy.data.cameras.new("PreviewCamera")))
    cam.data.lens = 50
    scene.camera = cam
    target = Vector((0, 0, 0.65))
    for suffix, pos in (("front", (4.6, 5.4, 2.1)), ("rear", (-4.6, -5.4, 2.3)), ("side", (7.5, 0.0, 1.2))):
        cam.location = pos
        cam.rotation_euler = (target - Vector(pos)).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.abspath(f"{path_stem}_{suffix}.png")
        bpy.ops.render.render(write_still=True)
        print("preview:", scene.render.filepath)


# --------------------------------------------------------------------------
# Main
# --------------------------------------------------------------------------


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    args = {}
    for i in range(0, len(argv) - 1, 2):
        args[argv[i].lstrip("-")] = argv[i + 1]
    return args


def export_glb(path, objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    kwargs = dict(filepath=os.path.abspath(path), export_format="GLB", use_selection=True,
                  export_apply=True, export_yup=True, export_cameras=False, export_lights=False)
    try:
        bpy.ops.export_scene.gltf(**kwargs)
    except TypeError:
        # Option names drift between Blender versions; the essentials never have.
        bpy.ops.export_scene.gltf(filepath=kwargs["filepath"], export_format="GLB", use_selection=True)
    print("exported:", kwargs["filepath"])


def main():
    args = parse_args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    make_materials()

    parts = [
        part("LowerBody", build_lower_body, bevel=0.04),
        part("Cabin", build_cabin, bevel=0.03),
        part("Pillars", build_pillars),
        part("Trim", build_trim, bevel=0.025),
        part("Details", build_details, bevel=0.01),
    ]
    numbers = [number_text(1), number_text(-1)]
    force = {obj.name: M["Trim"] for obj in numbers}
    body = link(bpy.data.objects.new("Body", merge("Body", parts + numbers, force)))

    wheel_mesh = merge("Wheel", [part("Tire", build_tire, bevel=0.05), part("Rim", build_rim, bevel=0.01)])
    wheels = []
    for name, x, y in (("Wheel_FL", -WHEEL_X, FRONT_AXLE_Y), ("Wheel_FR", WHEEL_X, FRONT_AXLE_Y),
                       ("Wheel_RL", -WHEEL_X, REAR_AXLE_Y), ("Wheel_RR", WHEEL_X, REAR_AXLE_Y)):
        obj = link(bpy.data.objects.new(name, wheel_mesh))
        obj.location = (x, y, WHEEL_RADIUS)
        if x < 0:
            obj.rotation_euler = (0, 0, math.pi)  # hub cap faces outward on the left side
        wheels.append(obj)

    bpy.context.view_layer.update()
    tris = sum(len(p.vertices) - 2 for p in body.data.polygons)
    tris += 4 * sum(len(p.vertices) - 2 for p in wheel_mesh.polygons)
    print(f"body polys: {len(body.data.polygons)}, wheel polys: {len(wheel_mesh.polygons)}, approx tris: {tris}")
    lo = Vector([min(v.co[i] for v in body.data.vertices) for i in range(3)])
    hi = Vector([max(v.co[i] for v in body.data.vertices) for i in range(3)])
    print(f"body bounds: min {tuple(round(c, 3) for c in lo)} max {tuple(round(c, 3) for c in hi)}")

    if "glb" in args:
        export_glb(args["glb"], [body] + wheels)
    if "preview" in args:
        preview(args["preview"])
    if "blend" in args:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args["blend"]))
        print("saved:", os.path.abspath(args["blend"]))


main()
