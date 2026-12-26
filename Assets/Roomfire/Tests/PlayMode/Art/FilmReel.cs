using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// Films the game picture by picture, however long each takes to draw: while <see cref="Time.captureDeltaTime"/> is set
    /// every frame of the game is the next picture, and the engine mixes just the sound that belongs to it. A picture is
    /// taken before the next frame begins, so the screens, the weapon and the flash of a shot are as that frame left them.
    /// A scene is a folder of numbered JPEGs and a file of its sound (32-bit floats, the channels side by side); the workflow
    /// film.yml makes a video of each.
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    public sealed class FilmReel : MonoBehaviour
    {
        /// <summary>A picture on its way to the disk.</summary>
        private sealed class Sheet
        {
            /// <summary>The room and the weapon, in linear light, as half floats: red, green, blue, cover.</summary>
            public ushort[] Room;
            /// <summary>The screens over them, their colours already multiplied by how much they cover.</summary>
            public Color32[] Screens;
            public byte[] Picture;
        }

        private const int Sheets = 4, Fine = 1 << 14, Quality = 95;

        /// <summary>Draws the room and the weapon once more, in full size, and gives them and the screens.</summary>
        public Func<(RenderTexture Room, RenderTexture Screens)> Draw;
        /// <summary>Before anything of the next frame has happened.</summary>
        public Action Between;

        private readonly BlockingCollection<Sheet> _free = new BlockingCollection<Sheet>();
        private readonly float[] _light = new float[1 << 16], _linear = new float[256];
        private readonly byte[] _shade = new byte[Fine + 1];
        private Texture2D _room, _screens;
        private string _folder, _scene;
        private FileStream _sound;
        private int _wide, _high, _channels, _pictures;
        private volatile Exception _wrong;
        private bool _runs;

        /// <summary>Everything goes into <paramref name="folder"/>, which is made.</summary>
        public void Begin(string folder, int wide, int high)
        {
            _folder = folder;
            _wide = wide;
            _high = high;
            _room = new Texture2D(wide, high, TextureFormat.RGBAHalf, false, true);
            _screens = new Texture2D(wide, high, TextureFormat.RGBA32, false);
            for (int i = 0; i < _light.Length; i++)
            {
                float v = Mathf.HalfToFloat((ushort)i);
                _light[i] = v > 0f ? Mathf.Min(v, 1f) : 0f; // nothing below, and no number either
            }
            for (int i = 0; i < _linear.Length; i++) _linear[i] = Mathf.GammaToLinearSpace(i / 255f);
            for (int i = 0; i <= Fine; i++) _shade[i] = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(i / (float)Fine) * 255f);
            for (int i = 0; i < Sheets; i++)
                _free.Add(new Sheet { Room = new ushort[wide * high * 4], Screens = new Color32[wide * high], Picture = new byte[wide * high * 3] });

            _channels = AudioSettings.speakerMode == AudioSpeakerMode.Mono ? 1 : 2;
            _runs = AudioRenderer.Start();
            if (!_runs) throw new InvalidOperationException("the engine does not mix the sound for a film");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "sound.txt"), AudioSettings.outputSampleRate + " " + _channels + "\n");
        }

        /// <summary>From this frame on.</summary>
        public void Open(string scene)
        {
            Close();
            Directory.CreateDirectory(Path.Combine(_folder, scene));
            _sound = File.Create(Path.Combine(_folder, scene + ".f32"));
            _scene = scene;
            _pictures = 0;
        }

        /// <summary>The frame before this one was the scene's last.</summary>
        public void Close()
        {
            if (_scene == null) return;
            Debug.Log("[film] " + _scene + ": " + _pictures + " pictures");
            _scene = null;
            _sound.Dispose();
        }

        /// <summary>The last picture is on the disk after this.</summary>
        public void End()
        {
            Close();
            if (_runs) AudioRenderer.Stop();
            _runs = false;
            for (int i = 0; i < Sheets; i++) _free.Take();
            if (_wrong != null) throw new IOException("a picture of the film was not written", _wrong);
        }

        private void Update()
        {
            if (!_runs) return;
            Between?.Invoke();
            using (var sound = new NativeArray<float>(AudioRenderer.GetSampleCountForCaptureFrame() * _channels, Allocator.Temp))
            {
                AudioRenderer.Render(sound); // in every frame, or the next one gets this one's as well
                if (_scene == null) return;
                byte[] bytes = sound.Reinterpret<byte>(sizeof(float)).ToArray();
                _sound.Write(bytes, 0, bytes.Length);
            }
            var sheet = _free.Take(); // waits for the oldest picture when all are still being written
            var (room, screens) = Draw();
            Copy(room, _room, sheet.Room);
            Copy(screens, _screens, sheet.Screens);
            string file = Path.Combine(_folder, _scene, (++_pictures).ToString("00000") + ".jpg");
            Task.Run(() =>
            {
                try { Develop(sheet, file); }
                catch (Exception e) { _wrong = e; }
                finally { _free.Add(sheet); }
            });
        }

        private static void Copy<T>(RenderTexture from, Texture2D by, T[] to) where T : struct
        {
            var was = RenderTexture.active;
            RenderTexture.active = from;
            by.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
            RenderTexture.active = was;
            by.GetRawTextureData<T>().CopyTo(to);
        }

        /// <summary>The screens over the room, blended in linear light as on a phone (PlayedGame.See, away from the engine's own thread).</summary>
        private void Develop(Sheet sheet, string file)
        {
            var room = sheet.Room;
            var screens = sheet.Screens;
            var picture = sheet.Picture;
            for (int i = 0, from = 0, to = 0; i < screens.Length; i++, from += 4, to += 3)
            {
                Color32 over = screens[i];
                float through = 1f - over.a / 255f;
                picture[to] = Shade(_linear[over.r] + through * _light[room[from]]);
                picture[to + 1] = Shade(_linear[over.g] + through * _light[room[from + 1]]);
                picture[to + 2] = Shade(_linear[over.b] + through * _light[room[from + 2]]);
            }
            File.WriteAllBytes(file, ImageConversion.EncodeArrayToJPG(picture, GraphicsFormat.R8G8B8_SRGB, (uint)_wide, (uint)_high, 0, Quality));
        }

        private byte Shade(float linear) => _shade[(int)(Mathf.Clamp01(linear) * Fine + 0.5f)];

        private void OnDestroy()
        {
            if (_runs) AudioRenderer.Stop();
            _sound?.Dispose();
            Destroy(_room);
            Destroy(_screens);
        }
    }
}
