using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestMountSurface()
        {
            var top = new MountSurface(-0.01f, 0.15f, 0.02f, true);
            var bottom = new MountSurface(-0.01f, 0.15f, 0.02f, false);
            foreach (var probe in new[] { top, bottom })
            {
                Assert(probe.Read(9f) == 9f, "missing mesh uses fallback");
                probe.Add(0,0,0, 0,0,0, 0,0,0);
                probe.Add(0,0,7, 1,1,7, 1,0,7);
                Assert(probe.Read(9f) == 9f, "ignore degenerate or off-axis triangles");
                // No vertices near the footprint. Two opposite winding orders and a sloping roof.
                probe.Add(-0.05f,0,0.08f, 0.05f,0,0.08f, -0.01f,0.30f,0.12f);
                probe.Add(0.05f,0,0.03f, -0.05f,0,0.03f, -0.01f,0.30f,0.03f);
                probe.Add(-0.03f,0.149f,1f, 0.01f,0.149f,1f, -0.01f,0.151f,1f);
            }
            Assert(Math.Abs(top.Read(0) - 0.10f) < 0.001f, "reject a narrow sight post");
            Assert(Math.Abs(bottom.Read(0) - 0.03f) < 0.0001f, "pick the lower contact face");
        }
    }
}
