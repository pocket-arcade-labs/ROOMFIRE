using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Roomfire.CameraRig
{
    /// <summary>
    /// The player's own room in the browser version (DECISIONS 218). A browser has no AR, but the page round the game
    /// (tools/web) can read the phone's back camera. It puts the picture into a texture here and says how the phone was held
    /// when it was taken, so that the picture and what the game draws over it belong together. The picture lies behind
    /// everything as the app's does, the look control turns with the phone (<see cref="EditorLookCamera.OnTheSpot"/>), and a
    /// small copy of it gives the light on the weapon and the colours of dust and chips. The page keeps the camera on for as
    /// long as it is asked, which is while this is enabled: not in the photographed room.
    /// </summary>
    [DefaultExecutionOrder(-50)] // before the look control: the picture and the turn it was taken with, in the same frame
    public sealed class PageCamera : MonoBehaviour
    {
        /// <summary>What the page answers, added up.</summary>
        internal const int HasPicture = 1, HasSmall = 2, HasTurn = 4;
        /// <summary>
        /// What it tells: 0 to 3 how the picture lies on the screen (PagePicture.shader), 4 the view's angle top to bottom
        /// (degrees), 5 to 8 how the phone was held (x y z w, as <see cref="EditorLookCamera.Hold"/> takes it).
        /// </summary>
        internal const int Tolds = 9;
        /// <summary>The small copy: this many points of four bytes.</summary>
        internal const int SmallWidth = 32, SmallHeight = 24;

        private static readonly int PictureId = Shader.PropertyToID("_Picture"), TurnedId = Shader.PropertyToID("_Turned");

        private readonly float[] _told = new float[Tolds];
        private readonly byte[] _small = new byte[SmallWidth * SmallHeight * 4];
        private ArRig _rig;
        private ArLightEstimator _light;
        private Texture2D _picture;
        private int _id;
        private Material _material;
        private MeshRenderer _screen;
        private bool _shown, _any;

        /// <summary>What the small copy says: light and colours.</summary>
        public SeenLight Seen { get; } = new SeenLight();

        /// <summary>Who hands over the pictures: the page, or a test.</summary>
        internal Func<int, float[], byte[], int> Source = FromPage;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int RoomfireOwnRoom();
        [DllImport("__Internal")] private static extern int RoomfirePicture(int texture, float[] told, int tolds, byte[] small, int bytes);

        /// <summary>The page round the game has the phone's camera, and the player wants to see their own room.</summary>
        public static bool There => RoomfireOwnRoom() != 0;
        private static int FromPage(int texture, float[] told, byte[] small) => RoomfirePicture(texture, told, told.Length, small, small.Length);
#else
        public static bool There => false;
        private static int FromPage(int texture, float[] told, byte[] small) => 0;
#endif

        public static PageCamera Create(ArRig rig, ArLightEstimator light)
        {
            var go = new GameObject("PagePicture");
            go.transform.SetParent(rig.WorldCamera.transform, false);
            var page = go.AddComponent<PageCamera>();
            page._rig = rig;
            page._light = light;
            page.Build();
            return page;
        }

        private void Build()
        {
            // In plain bytes, as the browser copies a video fastest; the shader makes light of them. The page gives it its size.
            _picture = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { name = "PagePicture", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _picture.Apply(false, true);
            _id = (int)_picture.GetNativeTexturePtr().ToInt64(); // in a browser a small number
            _material = new Material(Resources.Load<Shader>("Shaders/PagePicture")) { name = "PagePicture" };
            _material.SetTexture(PictureId, _picture);
            var mesh = new Mesh
            {
                name = "PagePicture",
                vertices = new[] { new Vector3(-1f, -1f), new Vector3(-1f, 1f), new Vector3(1f, 1f), new Vector3(1f, -1f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
                bounds = new Bounds(Vector3.zero, Vector3.one * 100f), // always before the lens
            };
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            _screen = gameObject.AddComponent<MeshRenderer>();
            _screen.sharedMaterial = _material;
            _screen.shadowCastingMode = ShadowCastingMode.Off;
            _screen.receiveShadows = false;
            _screen.lightProbeUsage = LightProbeUsage.Off;
            _screen.reflectionProbeUsage = ReflectionProbeUsage.Off;
            _screen.enabled = false;
        }

        /// <summary>The picture is behind the game, or not: a mode in the player's own room is open.</summary>
        public void Show(bool on)
        {
            _shown = on;
            _screen.enabled = on && _any;
        }

        private void Update()
        {
            int says = Source(_shown ? _id : 0, _told, _small);
            if ((says & HasPicture) == 0) return; // the camera starts, or has nothing new to say: the last picture stays
            _any = true;
            _screen.enabled = _shown;
            _material.SetVector(TurnedId, new Vector4(_told[0], _told[1], _told[2], _told[3]));
            _rig.WorldCamera.fieldOfView = _told[4];
            if ((says & HasTurn) != 0) _rig.Look.Hold(new Quaternion(_told[5], _told[6], _told[7], _told[8]).normalized);
            if ((says & HasSmall) == 0) return;
            Seen.Read(_small, SmallWidth, SmallHeight);
            _light.Measured(Seen.Brightness, new Color(Seen.LightR, Seen.LightG, Seen.LightB));
        }

        /// <summary>For tests: a picture that no page has put into the texture.</summary>
        internal void Draw(Texture picture) => _material.SetTexture(PictureId, picture);

        private void OnDestroy()
        {
            Destroy(_material);
            Destroy(_picture);
            if (TryGetComponent(out MeshFilter shape)) Destroy(shape.sharedMesh);
        }
    }
}
