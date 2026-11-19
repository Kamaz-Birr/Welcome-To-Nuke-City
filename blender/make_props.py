"""Generates the roadside props: a coconut palm, a shade tree and a street lamp.

    blender --background --factory-startup --python blender/make_props.py -- --out assets/props --preview blender/previews

Low-poly and flat-shaded like the car; Godot turns the materials toon.
Each prop stands on its origin. The lamp's arm reaches along +X, which the
track builder points at the road.
"""
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = os.path.abspath(argv[argv.index("--out") + 1] if "--out" in argv else "assets/props")
PREVIEW = os.path.abspath(argv[argv.index("--preview") + 1]) if "--preview" in argv else None


def srgb(h):
    h = h.lstrip("#")
    c = [int(h[i:i + 2], 16) / 255 for i in (0, 2, 4)]
    return [x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c] + [1.0]


def material(name, hexcol, rough=0.8, emit=None, strength=2.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    m.diffuse_color = srgb(hexcol)          # what the Workbench preview shows
    p = m.node_tree.nodes["Principled BSDF"]
    p.inputs["Base Color"].default_value = srgb(hexcol)
    p.inputs["Roughness"].default_value = rough
    if emit:
        p.inputs["Emission Color"].default_value = srgb(emit)
        p.inputs["Emission Strength"].default_value = strength
    return m


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def obj_from_bm(name, bm, mats):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for m in mats:
        me.materials.append(m)
    for poly in me.polygons:
        poly.use_smooth = True
    try:
        me.set_sharp_from_angle(angle=math.radians(40))   # round trunks and canopies, crisp creases
    except AttributeError:
        pass
    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def add_cyl(bm, r0, r1, h, segs, mat, xform):
    res = bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=r0, radius2=r1, depth=h)
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mat
    bmesh.ops.transform(bm, matrix=xform @ Matrix.Translation((0, 0, h / 2)), verts=res["verts"])


def add_ico(bm, r, subdiv, mat, xform):
    res = bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=r)
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mat
    bmesh.ops.transform(bm, matrix=xform, verts=res["verts"])


def add_box(bm, size, mat, xform):
    res = bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=size, verts=res["verts"])
    for f in {f for v in res["verts"] for f in v.link_faces}:
        f.material_index = mat
    bmesh.ops.transform(bm, matrix=xform, verts=res["verts"])


# --------------------------------------------------------------------------
def make_palm():
    reset()
    trunk_m = material("PalmTrunk", "#8A6A4A")
    band_m = material("PalmBand", "#6E5138")
    leaf_m = material("PalmLeaf", "#4E7F34")
    nut_m = material("Coconut", "#7A5A2A")
    bm = bmesh.new()
    # a gently leaning, curved trunk in banded segments
    segs, height = 9, 7.4
    lean = 0.9
    top = Vector((0, 0, 0))
    for i in range(segs):
        t0, t1 = i / segs, (i + 1) / segs
        p0 = Vector((lean * t0 ** 2, 0, height * t0))
        p1 = Vector((lean * t1 ** 2, 0, height * t1))
        d = p1 - p0
        r0 = 0.24 - 0.09 * t0
        r1 = 0.24 - 0.09 * t1
        rot = Vector((0, 0, 1)).rotation_difference(d.normalized()).to_matrix().to_4x4()
        add_cyl(bm, r0, r1 * 1.08, d.length, 7, 0 if i % 2 == 0 else 1, Matrix.Translation(p0) @ rot)
        top = p1
    # fronds: tapered strips that arch out and droop
    for k in range(9):
        a = k / 9 * math.tau + (0.3 if k % 2 else 0.0)
        length = 3.6 if k % 2 == 0 else 3.0
        n = 6
        verts_l, verts_r = [], []
        for j in range(n + 1):
            t = j / n
            along = length * t
            droop = 1.1 * t ** 1.6 - 0.35 * t
            w = 0.55 * math.sin(math.pi * min(t * 1.15, 1.0)) + 0.05
            centre = top + Vector((math.cos(a) * along, math.sin(a) * along, -droop * length * 0.45))
            side = Vector((-math.sin(a), math.cos(a), 0)) * w
            dip = Vector((0, 0, -0.18 * w))
            verts_l.append(bm.verts.new(centre + side + dip))
            verts_r.append(bm.verts.new(centre - side + dip))
        mid = [bm.verts.new(top + Vector((math.cos(a) * length * j / n, math.sin(a) * length * j / n,
                                            -(1.1 * (j / n) ** 1.6 - 0.35 * j / n) * length * 0.45 + 0.08)))
               for j in range(n + 1)]
        for j in range(n):
            for strip in ((verts_l, mid), (mid, verts_r)):
                f = bm.faces.new((strip[0][j], strip[0][j + 1], strip[1][j + 1], strip[1][j]))
                f.material_index = 2
    for k in range(3):
        a = k / 3 * math.tau + 0.4
        add_ico(bm, 0.2, 1, 3, Matrix.Translation(top + Vector((math.cos(a) * 0.28, math.sin(a) * 0.28, -0.35))))
    ob = obj_from_bm("Palm", bm, [trunk_m, band_m, leaf_m, nut_m])
    return ob


def make_shade_tree():
    reset()
    bark = material("Bark", "#6B4E36")
    leaf_a = material("Canopy", "#466F35")
    leaf_b = material("CanopyLight", "#5A8540")
    bm = bmesh.new()
    add_cyl(bm, 0.32, 0.22, 3.0, 7, 0, Matrix())
    for (x, y, z, r, m) in ((0, 0, 4.4, 2.3, 1), (1.2, 0.4, 3.9, 1.6, 2), (-1.1, -0.5, 4.0, 1.7, 2),
                            (0.2, -1.1, 4.8, 1.5, 1), (-0.3, 1.0, 5.2, 1.4, 2)):
        add_ico(bm, r, 1, m, Matrix.Translation((x, y, z)))
    return obj_from_bm("ShadeTree", bm, [bark, leaf_a, leaf_b])


def make_lamp():
    reset()
    metal = material("LampMetal", "#7D838C", rough=0.5)
    base = material("LampBase", "#3A3D44")
    light = material("LampLight", "#FFF3C8", emit="#FFE9B0", strength=3.0)
    bm = bmesh.new()
    add_cyl(bm, 0.26, 0.22, 0.9, 8, 1, Matrix())
    add_cyl(bm, 0.12, 0.08, 9.0, 8, 0, Matrix())
    # arm: a slight upward sweep out over the road (+X)
    arm_len = 2.6
    add_cyl(bm, 0.06, 0.05, arm_len, 6, 0, Matrix.Translation((0, 0, 8.7)) @ Matrix.Rotation(math.radians(84), 4, "Y"))
    add_box(bm, (0.9, 0.36, 0.16), 0, Matrix.Translation((arm_len + 0.25, 0, 8.98)))
    add_box(bm, (0.78, 0.28, 0.04), 2, Matrix.Translation((arm_len + 0.25, 0, 8.88)))
    return obj_from_bm("StreetLamp", bm, [metal, base, light])


def export(ob, name):
    os.makedirs(OUT, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    path = os.path.join(OUT, f"{name}.glb")
    try:
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_apply=True,
                                  export_yup=True)
    except TypeError:
        bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True)
    print("wrote", path)
    if PREVIEW:
        preview(ob, os.path.join(PREVIEW, f"{name}.png"))


def preview(ob, path):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
    scene.display.shading.show_object_outline = True
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("W"); scene.world = world
    world.color = (0.9, 0.9, 0.92)
    bb = [ob.matrix_world @ Vector(c) for c in ob.bound_box]
    centre = sum(bb, Vector()) / 8
    size = max((max(v[i] for v in bb) - min(v[i] for v in bb)) for i in range(3))
    cam = bpy.data.objects.new("Cam", bpy.data.cameras.new("Cam"))
    scene.collection.objects.link(cam)
    cam.location = centre + Vector((size * 1.3, -size * 1.6, size * 0.6))
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    os.makedirs(os.path.dirname(path), exist_ok=True)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


for maker, name in ((make_palm, "palm"), (make_shade_tree, "shade_tree"), (make_lamp, "street_lamp")):
    ob = maker()
    export(ob, name)
