using System;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class JsonLiteTests
    {
        [Test]
        public void ReadsNestedObjectsInKeyOrder()
        {
            var root = JsonLite.Parse("{\"b\": {\"x\": [1, -2.5e-1, 3]}, \"a\": null, \"c\": true, \"d\": \"q\\\"\\u0041\"}");
            CollectionAssert.AreEqual(new[] { "b", "a", "c", "d" }, JsonLite.Keys(root));
            CollectionAssert.AreEqual(new[] { 1f, -0.25f, 3f }, JsonLite.Floats(JsonLite.Get(JsonLite.Get(root, "b"), "x")));
            Assert.IsNull(JsonLite.Get(root, "a"));
            Assert.AreEqual(true, JsonLite.Get(root, "c"));
            Assert.AreEqual("q\"A", JsonLite.Get(root, "d"));
            Assert.IsNull(JsonLite.Get(root, "missing"));
        }

        [Test]
        public void EmptyContainersAndWhitespace()
        {
            var root = JsonLite.Parse(" \n{ \"o\" : { } , \"a\" : [ ] }\r\n");
            Assert.AreEqual(0, JsonLite.AsObject(JsonLite.Get(root, "o")).Count);
            Assert.AreEqual(0, JsonLite.AsArray(JsonLite.Get(root, "a")).Count);
        }

        [Test]
        public void FloatsRejectsMixedArrays()
        {
            Assert.IsNull(JsonLite.Floats(JsonLite.Parse("[1, \"x\"]")));
            Assert.IsNull(JsonLite.Floats(JsonLite.Parse("{}")));
        }

        [Test]
        public void BadInputThrows([Values("{", "[1,", "{\"a\" 1}", "[1] x", "\"open", "{\"a\":tru}")] string text)
        {
            Assert.Throws<FormatException>(() => JsonLite.Parse(text));
        }

        [Test]
        public void NumbersIgnoreTheCurrentCulture()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.AreEqual(0.5, (double)JsonLite.Parse("0.5"));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
            Assert.IsInstanceOf<List<object>>(JsonLite.Parse("[0]"));
        }
    }
}
