using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.UiV2
{
    /// <summary>
    /// The game's menu screens (RfMenu) as the game shows them: each opens, draws its state, is laid out
    /// without cut or overlapping controls at the two reference phones, and prints its picture to the log
    /// (menu_home_2340x1080.png, read with tools/ui/fetch_snapshots.py). Back on the screens the game's
    /// flow owns asks the game and moves nothing by itself.
    /// </summary>
    public sealed class UiV2MenuTests
    {
        private RenderTexture _rt;
        private PanelSettings _panel;
        private GameObject _go;
        private RfMenu _menu;

        private IEnumerator Open(Vector2Int size)
        {
            _rt = new RenderTexture(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _rt.Create();
            _panel = UiV2TextTests.Panel(_rt);
            _panel.clearColor = true;
            _panel.colorClearValue = new Color32(0x3A, 0x38, 0x35, 0xFF); // a lit room behind the menus
            _go = new GameObject("UiV2MenuTests");
            var doc = _go.AddComponent<UIDocument>();
            doc.panelSettings = _panel;
            yield return null;
            _menu = new RfMenu(doc.rootVisualElement);
            Fill(_menu.State);
        }

        private static void Fill(RfMenuState s)
        {
            s.PlayerName = "Noa";
            s.Level = 12;
            s.LevelProgress = 0.4f;
            s.BestWave = 9;
            s.IsHost = true;
            s.RoomCode = "K7Q2";
            s.RoomNote = "Friends scan this code, then point their camera at the sync code.";
            s.JoinQr = Texture2D.grayTexture;
            s.ScanTitle = "SCAN THE HOST'S QR CODE";
            s.ScanText = "On the host's phone: PLAY WITH FRIENDS, then HOST A ROOM.";
            s.ResultTitle = "VICTORY";
            s.ResultMvp = "NOA";
            s.ResultXp = "+1240 XP   LEVEL 12";
            s.HasRecap = true;
            s.PauseNote = "The match keeps running while this is open.";
            s.ReanchorLabel = "SHOW SYNC CODE";
            s.LeaveTitle = "LEAVE THE MATCH?";
            s.LeaveText = "You leave the room. The match goes on without you.";
            string[] names = { "Noa", "Itai", "Yoav", "Dana", "Maya", "Gal", "Christopher", "Maximilian" };
            for (int i = 0; i < names.Length; i++)
                s.Players.Add(new RfMenuPlayer
                {
                    Name = names[i], Team = i % 2 == 0 ? Team.Alpha : Team.Bravo, IsLocal = i == 0, IsHost = i == 0,
                    Kills = 14 - i, Deaths = 4 + i, Score = 1500 - i * 130,
                });
        }

        [TearDown]
        public void Close()
        {
            if (_go != null) Object.Destroy(_go);
            if (_panel != null) { _panel.targetTexture = null; Object.Destroy(_panel); }
            if (_rt != null) { _rt.Release(); Object.Destroy(_rt); }
        }

        private static IEnumerator Settle()
        {
            // past the screen change (motion and input lock), then a few drawn frames
            float until = Time.realtimeSinceStartup + 0.7f;
            while (Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 5; i++) yield return null;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator EveryScreenOpensAndFits()
        {
            string[] flow = { RfMenu.Safety, RfMenu.Home, RfMenu.Friends, RfMenu.Scan, RfMenu.Lobby, RfMenu.Pause, RfMenu.Results };
            var defects = new List<string>();
            bool draws = SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;
            var stack = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            try
            {
                foreach (var size in UiV2SnapshotTests.Sizes)
                {
                    yield return Open(size);
                    foreach (var id in flow)
                    {
                        _menu.Show(id);
                        yield return Settle();
                        Assert.AreEqual(id, _menu.Current);
                        Look(id, size, draws, defects);
                    }
                    _menu.State.IsHost = false;
                    _menu.Show(RfMenu.Lobby);
                    yield return Settle();
                    Look("guest", size, draws, defects);
                    _menu.Show(RfMenu.Home);
                    yield return Settle();
                    foreach (var id in new[] { RfMenu.Modes, RfMenu.Armoury, RfMenu.Settings, RfMenu.Licences })
                    {
                        _menu.Shell.Push(id);
                        yield return Settle();
                        Assert.AreEqual(id, _menu.Current);
                        Assert.AreEqual(RfMenu.Home, _menu.Flow, "a screen opened over Home leaves the flow where it was");
                        Look(id, size, draws, defects);
                        _menu.Shell.Pop();
                        yield return Settle();
                    }
                    _menu.Hide();
                    Assert.IsNull(_menu.Current);
                    Close();
                    yield return null;
                }
            }
            finally
            {
                Application.SetStackTraceLogType(LogType.Log, stack);
            }
            Assert.IsEmpty(defects, "menu screens with defects:\n" + string.Join("\n", defects));
        }

        private void Look(string id, Vector2Int size, bool draws, List<string> defects)
        {
            string file = "menu_" + id + "_" + size.x + "x" + size.y + ".png";
            var screen = _menu.Shell.Current;
            foreach (var d in UiV2SnapshotTests.CutItems(screen)) defects.Add(file + ": " + d);
            foreach (var d in UiV2SnapshotTests.OverlappingControls(screen)) defects.Add(file + ": " + d);
            if (!draws) return;
            var prev = RenderTexture.active;
            RenderTexture.active = _rt;
            var tex = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        [UnityTest]
        public IEnumerator BackAsksTheGame()
        {
            yield return Open(UiV2SnapshotTests.Sizes[0]);
            var asked = new List<string>();
            int resumed = 0, left = 0;
            _menu.BackRequested += asked.Add;
            _menu.ResumeRequested += () => resumed++;
            _menu.LeaveRoomRequested += () => left++;
            foreach (var id in new[] { RfMenu.Friends, RfMenu.Scan })
            {
                _menu.Show(id);
                yield return Settle();
                Assert.IsTrue(_menu.Shell.HandleBack());
                Assert.AreEqual(id, _menu.Current);
            }
            CollectionAssert.AreEqual(new[] { RfMenu.Friends, RfMenu.Scan }, asked);
            _menu.Show(RfMenu.Pause);
            yield return Settle();
            _menu.Shell.HandleBack();
            Assert.AreEqual(1, resumed, "back on the pause screen resumes");
            _menu.Show(RfMenu.Lobby);
            yield return Settle();
            _menu.Shell.HandleBack();
            Assert.AreEqual("leave-room", _menu.Shell.Stack.TopOverlay, "leaving a room asks first");
            Assert.AreEqual(0, left);
            _menu.Show(RfMenu.Home);
            yield return Settle();
            Assert.IsNull(_menu.Shell.Stack.TopOverlay);
            Assert.IsFalse(_menu.Shell.HandleBack(), "Home leaves back to the system");
        }
    }
}
