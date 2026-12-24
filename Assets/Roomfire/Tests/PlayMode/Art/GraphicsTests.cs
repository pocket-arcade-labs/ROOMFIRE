using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Tests.Art
{
    public class GraphicsTests
    {
        /// <summary>An engine that cannot draw with Vulkan goes on with OpenGL and says nothing ([tests ... vulkan], ci.yml).</summary>
        [Test]
        public void VulkanWhereItIsAskedFor()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-force-vulkan") >= 0)
                Assert.AreEqual(GraphicsDeviceType.Vulkan, SystemInfo.graphicsDeviceType);
        }
    }
}
