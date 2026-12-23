using System.Collections.Generic;
using UnityEngine;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// The room of the browser version (DECISIONS 168): a photographed one, in place of the camera's picture. One
    /// panorama (tools/web/room.jpg) lies on the inside of a box of the room's own measures, each point in the colour
    /// the lens saw in its direction. From where the lens stood that is the photograph itself, and a step to the side
    /// moves the walls as walls move.
    ///
    /// The measures are read off the panorama: how far below the horizon a wall meets the floor gives its distance in
    /// lens heights, and the front door (2.03 m) gives the lens height. Directions are the panorama's columns in
    /// degrees, to the right. Only the build for browsers carries the picture (CiBuild.Web), so everywhere else
    /// <see cref="Picture"/> is null and the plain virtual room stands in.
    /// </summary>
    internal static class PhotoRoom
    {
        public const float LensHeight = 1.35f;
        private const float Height = 3.16f;
        /// <summary>The column the player looks at first: the window at the left, the empty wall in front.</summary>
        private const float Ahead = 268f;
        /// <summary>The column that looks straight at the wall with the window. The others follow at right angles.</summary>
        private const float WindowAt = 205f;
        // From the lens to the wall with the window, the empty one to the right of it, the one with the kitchen, and the hall's.
        private const float Window = 1.96f, Empty = 2.59f, Kitchen = 2.65f, Hall = 2.39f;
        private const float WallTop = 2.6f;
        /// <summary>Nobody gets nearer to a wall than this: the picture on it falls apart.</summary>
        private const float Clear = 0.7f;

        private static readonly Quaternion Turned = Quaternion.Euler(0f, WindowAt - Ahead, 0f);
        /// <summary>Which way the light goes: in through the window and down to the bright patch on the floor.</summary>
        public static readonly Quaternion Sun = Turned * Quaternion.Euler(45f, 157f, 0f);
        private static Texture2D _picture;
        private static bool _asked;

        public static Texture2D Picture
        {
            get
            {
                if (_asked) return _picture;
                _asked = true;
                _picture = Resources.Load<Texture2D>("Generated/PhotoRoom");
                return _picture;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget() => _asked = false;

        /// <summary>The nearest place to this one that is well inside the room, at a height somebody can have there.</summary>
        public static Vector3 Within(Vector3 place)
        {
            Vector3 p = Quaternion.Inverse(Turned) * place;
            p.x = Mathf.Clamp(p.x, Clear - Hall, Empty - Clear);
            p.z = Mathf.Clamp(p.z, Clear - Kitchen, Window - Clear);
            p.y = Mathf.Clamp(p.y, 0.6f, 1.9f);
            return Turned * p;
        }

        /// <summary>The room standing on the height <paramref name="floor"/>, round the place where the player starts.</summary>
        public static GameObject Build(Transform parent, float floor)
        {
            var room = new GameObject("PhotoRoom");
            room.transform.SetParent(parent, false);
            room.transform.SetPositionAndRotation(new Vector3(0f, floor, 0f), Turned);

            var low = new Vector3(-Hall, 0f, -Kitchen);
            var high = new Vector3(Empty, Height, Window);
            var material = new Material(Resources.Load<Shader>("Shaders/PhotoRoom")) { name = "PhotoRoom" };
            material.SetTexture("_Panorama", Picture);
            material.SetVector("_Lens", new Vector4(0f, floor + LensHeight, 0f, 0f));
            material.SetFloat("_Ahead", Ahead / 360f);
            room.AddComponent<MeshFilter>().sharedMesh = Inside(low, high);
            var renderer = room.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            const float thick = 0.2f;
            Vector3 middle = (low + high) * 0.5f, size = high - low;
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 out1 = Vector3.zero, flat = size;
                out1[axis] = (size[axis] + thick) * 0.5f;
                flat[axis] = thick;
                Solid(room.transform, middle + out1, flat);
                Solid(room.transform, middle - out1, flat);
            }
            return room;
        }

        /// <summary>
        /// The walls for the drones. Holes open in the empty wall, in the strip beside the kitchen's opening and in the
        /// hall's wall up to the door; the window, the doors and the kitchen stay whole.
        /// </summary>
        public static void AddWalls(List<RoomWall> walls, float floor)
        {
            Add(walls, floor, new Vector3(Empty, 0f, -2.4f), new Vector3(Empty, 0f, 1.7f), Vector3.left, false);
            Add(walls, floor, new Vector3(1.07f, 0f, -Kitchen), new Vector3(Empty, 0f, -Kitchen), Vector3.forward, false);
            Add(walls, floor, new Vector3(-Hall, 0f, -2.56f), new Vector3(-Hall, 0f, -0.13f), Vector3.right, false);
            Add(walls, floor, new Vector3(-Hall, 0f, Window), new Vector3(Empty, 0f, Window), Vector3.back, true);
            Add(walls, floor, new Vector3(-Hall, 0f, -Kitchen), new Vector3(1.07f, 0f, -Kitchen), Vector3.forward, true);
            Add(walls, floor, new Vector3(-Hall, 0f, -0.13f), new Vector3(-Hall, 0f, Window), Vector3.right, true);
        }

        private static void Add(List<RoomWall> walls, float floor, Vector3 from, Vector3 to, Vector3 normal, bool whole)
        {
            Vector3 centre = Turned * ((from + to) * 0.5f), n = Turned * normal;
            centre.y = floor + WallTop * 0.5f;
            walls.Add(new RoomWall
            {
                Center = centre, Normal = n, Right = Vector3.Cross(Vector3.up, n),
                HalfWidth = Vector3.Distance(from, to) * 0.5f, HalfHeight = WallTop * 0.5f, StaysWhole = whole,
            });
        }

        private static void Solid(Transform room, Vector3 centre, Vector3 size)
        {
            var go = new GameObject("PhotoSurface") { layer = Layers.Room };
            go.transform.SetParent(room, false);
            go.transform.localPosition = centre;
            go.AddComponent<BoxCollider>().size = size;
        }

        /// <summary>A box seen from within: six faces that all look to the middle.</summary>
        private static Mesh Inside(Vector3 low, Vector3 high)
        {
            var points = new Vector3[24];
            var corners = new int[36];
            int p = 0, c = 0;
            for (int axis = 0; axis < 3; axis++)
            for (int end = 0; end < 2; end++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 at = Vector3.zero;
                    at[axis] = end == 0 ? low[axis] : high[axis];
                    at[u] = k == 1 || k == 2 ? high[u] : low[u];
                    at[v] = k >= 2 ? high[v] : low[v];
                    points[p + k] = at;
                }
                // Unity's front is clockwise: seen from within, the low end of an axis and its high end go round differently.
                int[] round = end == 0 ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
                foreach (int r in round) corners[c++] = p + r;
                p += 4;
            }
            var mesh = new Mesh { name = "PhotoRoom", vertices = points, triangles = corners };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
