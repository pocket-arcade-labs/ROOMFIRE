using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiNavQueueTests
    {
        private static UiScreenEntry E(string id) => new UiScreenEntry(id, UiScrim.Room);

        [Test]
        public void RequestsComeOutInOrder()
        {
            var q = new UiNavQueue();
            Assert.IsTrue(q.Add(new UiNavRequest(UiNavOp.Replace, "lobby")));
            Assert.IsTrue(q.Add(new UiNavRequest(UiNavOp.Push, "modes")));
            Assert.IsTrue(q.TryTake(out var a));
            Assert.IsTrue(q.TryTake(out var b));
            Assert.IsFalse(q.TryTake(out _));
            Assert.That(a, Is.EqualTo(new UiNavRequest(UiNavOp.Replace, "lobby")));
            Assert.That(b, Is.EqualTo(new UiNavRequest(UiNavOp.Push, "modes")));
        }

        [Test]
        public void TheSameRequestTwiceInARowIsKeptOnce()
        {
            var q = new UiNavQueue();
            q.Add(new UiNavRequest(UiNavOp.Push, "modes"));
            Assert.IsFalse(q.Add(new UiNavRequest(UiNavOp.Push, "modes")));
            q.Add(new UiNavRequest(UiNavOp.Pop));
            Assert.IsTrue(q.Add(new UiNavRequest(UiNavOp.Push, "modes")), "not in a row: both kept");
            Assert.That(q.Count, Is.EqualTo(3));
        }

        [Test]
        public void ALoopNeverPilesUpWork()
        {
            var q = new UiNavQueue();
            for (int i = 0; i < 20; i++) q.Add(new UiNavRequest(UiNavOp.Push, "s" + i));
            Assert.That(q.Count, Is.EqualTo(UiNavQueue.MaxPending));
            q.TryTake(out var first);
            Assert.That(first.Id, Is.EqualTo("s" + (20 - UiNavQueue.MaxPending)), "the oldest went");
            q.Clear();
            Assert.That(q.Count, Is.EqualTo(0));
        }

        [Test]
        public void ApplySaysWhetherTheStackMoved()
        {
            var stack = new UiScreenStack();
            var moves = new List<UiNavChange>();
            stack.Changed += moves.Add;
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Push, "home"), E), Is.EqualTo(UiNavResult.Moved));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Push, "home"), E), Is.EqualTo(UiNavResult.NoChange));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Push, "scan"), E), Is.EqualTo(UiNavResult.Moved));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Replace, "lobby"), E), Is.EqualTo(UiNavResult.Moved));
            Assert.That(stack.Top.Id, Is.EqualTo("lobby"));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.PopTo, "nowhere"), E), Is.EqualTo(UiNavResult.NoChange));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Pop), E), Is.EqualTo(UiNavResult.Moved));
            Assert.That(UiNavQueue.Apply(stack, new UiNavRequest(UiNavOp.Pop), E), Is.EqualTo(UiNavResult.NoChange), "the root never pops");
            Assert.That(moves.Count, Is.EqualTo(4));
        }

        [Test]
        public void ARequestThatNeedsAnIdChecksIt()
        {
            Assert.Throws<System.ArgumentException>(() => new UiNavRequest(UiNavOp.Push, null));
            Assert.Throws<System.ArgumentException>(() => new UiNavRequest(UiNavOp.PopTo, ""));
            Assert.That(new UiNavRequest(UiNavOp.Pop, "ignored").Id, Is.Null);
        }
    }
}
