"""Puts a circuit's exported city into one .blend for hand edits.

The Unity menu "Nuke City > Export Circuit for Blender" writes the city as
separate .glb files in Exports/<circuit>/. This script imports them all, one
collection per file, gives the ground its map (ground.png, packed into the
file) and saves Exports/<circuit>/<circuit>.blend.

    blender -b --factory-startup --python blender/assemble_city.py -- <project> <circuit>

1 unit = 1 m. Everything hangs under one root empty that turns the map
north-up; under it, every object keeps the game's own coordinates. The game
still builds the city from the track data: edits here don't reach the game by
themselves.
"""
import math
import os
import sys

import bpy

# File order is collection order in the outliner.
GROUPS = ["circuit", "side_roads", "bridges", "rail", "buildings", "barricades", "trees", "ground"]
WATER = (0.16, 0.25, 0.22, 1.0)   # Ground.shader's _WaterColour


def import_group(path, name):
    coll = bpy.data.collections.new(name)
    bpy.context.scene.collection.children.link(coll)
    layer = bpy.context.view_layer.layer_collection.children[coll.name]
    bpy.context.view_layer.active_layer_collection = layer
    bpy.ops.import_scene.gltf(filepath=path)
    return coll


def ground_material(mat, image):
    """Land colour from the map; where its alpha is 0 the ground is water."""
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    tex = nt.nodes.new("ShaderNodeTexImage")
    uv = nt.nodes.new("ShaderNodeUVMap")
    mix = nt.nodes.new("ShaderNodeMix")
    tex.image = image
    uv.uv_map = "UVMap"
    mix.data_type = "RGBA"
    mix.inputs[6].default_value = WATER            # A: water
    nt.links.new(uv.outputs["UV"], tex.inputs["Vector"])
    nt.links.new(tex.outputs["Alpha"], mix.inputs["Factor"])
    nt.links.new(tex.outputs["Color"], mix.inputs[7])   # B: land
    nt.links.new(mix.outputs[2], bsdf.inputs["Base Color"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    bsdf.inputs["Roughness"].default_value = 0.9
    for i, n in enumerate((uv, tex, mix, bsdf, out)):
        n.location = (-900 + 250 * i, 0)


def water_material(mat):
    bsdf = next(n for n in mat.node_tree.nodes if n.bl_idname == "ShaderNodeBsdfPrincipled")
    for link in list(bsdf.inputs["Base Color"].links):
        mat.node_tree.links.remove(link)
    bsdf.inputs["Base Color"].default_value = WATER
    bsdf.inputs["Roughness"].default_value = 0.1


def main():
    project, circuit = sys.argv[sys.argv.index("--") + 1:][:2]
    folder = os.path.join(project, "Exports", circuit)
    bpy.ops.wm.read_factory_settings(use_empty=True)

    for name in GROUPS:
        path = os.path.join(folder, name + ".glb")
        if os.path.exists(path):
            coll = import_group(path, name)
            meshes = [o.data for o in coll.objects if o.type == "MESH"]
            for me in meshes:
                me.calc_loop_triangles()
            tris = sum(len(me.loop_triangles) for me in meshes)
            print(f"ASSEMBLE {name}: {len(coll.objects)} objects, {tris:,} triangles")

    map_path = os.path.join(project, "Assets", "Tracks", circuit, "ground.png")
    ground = bpy.data.objects.get("Ground")
    if ground is not None and os.path.exists(map_path):
        image = bpy.data.images.load(map_path)
        image.pack()
        ground_material(ground.active_material, image)
    sea = bpy.data.objects.get("Sea")
    if sea is not None:
        water_material(sea.active_material)

    # Unity -> glTF -> Blender leaves the map turned 180 degrees (north
    # towards -Y). One root turns it back, so Top view has north up and east
    # right; every object keeps the game's coordinates as its local ones.
    # Zero the root's rotation before exporting pieces back to the game.
    root = bpy.data.objects.new(circuit, None)
    root.empty_display_type = "SINGLE_ARROW"
    root.empty_display_size = 200.0
    bpy.context.scene.collection.objects.link(root)
    for o in bpy.data.objects:
        if o is not root and o.parent is None:
            o.parent = root
    root.rotation_euler = (0.0, 0.0, math.pi)
    root["note"] = "Turns the game's world north-up. Set rotation to 0 before exporting back to Unity."
    bpy.context.view_layer.update()

    # The city is kilometres across: see all of it, from above the circuit.
    centre = (0.0, 0.0, 0.0)
    road = bpy.data.objects.get("Road")
    if road is not None:
        b = [road.matrix_world @ v.co for v in road.data.vertices]
        centre = tuple((min(p[k] for p in b) + max(p[k] for p in b)) * 0.5 for k in range(3))
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type == "VIEW_3D":
                    space.clip_start = 0.1
                    space.clip_end = 60000.0
                    if space.region_3d is not None:
                        space.region_3d.view_location = centre
                        space.region_3d.view_distance = 6000.0
    bpy.context.scene.unit_settings.system = "METRIC"

    out = os.path.join(folder, circuit + ".blend")
    bpy.context.preferences.filepaths.save_version = 0   # no .blend1 beside it
    bpy.ops.wm.save_as_mainfile(filepath=out, compress=True)
    print(f"ASSEMBLE saved {out} ({os.path.getsize(out) / 2**20:.0f} MB)")
    if ground is not None:
        xs = [(ground.matrix_world @ v.co).x for v in ground.data.vertices]
        ys = [(ground.matrix_world @ v.co).y for v in ground.data.vertices]
        print(f"ASSEMBLE ground x {min(xs):.1f}..{max(xs):.1f}, y {min(ys):.1f}..{max(ys):.1f}")


main()
