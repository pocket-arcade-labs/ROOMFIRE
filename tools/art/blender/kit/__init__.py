"""
Part kit for the weapon art pipeline v2 (tools/art/blender/kit, README.md there).

Modules (import the ones you need; all but patterns need Blender's bpy):
    core       2D profiles, prisms, lathes, lofts, sweeps, exact booleans, bevels, weighted normals,
               placement, mesh health (degenerate and sliver triangles)
    fasteners  pins (solid, roll, coiled, push), detents, slotted / hex / six-lobe screws, rivets, nuts
    rails      MIL-STD-1913 rail (45 degree flanks, 10 mm slot pitch), free-float accessory slots with chamfered
               entries, QD cups
    turned     barrel profiles, crowns, castle nut, A2-pattern birdcage flash hider, thread rings
    sheet      stamped sheet metal: bent shells, pressed ribs and grooves, weld beads, rivet rows
    moulded    polymer: drafted extrusions, parting-line ridges, ejector-pin marks
    patterns   height patterns (checkering, knurl, stipple, serrations) as numpy height fields
               (no bpy) and as normal-only floater meshes for the bake
    review     matcap and PBR studio renders in Cycles (headless)

Units: millimetres while building (1 Blender unit = 1 mm); core.to_metres() for the game frame.
"""
