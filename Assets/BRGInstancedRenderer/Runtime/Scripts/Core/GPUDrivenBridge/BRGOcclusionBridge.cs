// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    // internal BatchRendererGroup access for baked Umbra occlusion culling
    public static class BRGOcclusionBridge
    {
        // uses data baked from Umbra
        // better than GPU depth buffer occlusion culling since it's not 1 frame behind
        public static bool OcclusionTestAABB(IntPtr occlusionBuffer, Bounds aabb)
        {
            return BatchRendererGroup.OcclusionTestAABB(occlusionBuffer, aabb);
        }

        public static IntPtr GetOcclusionBuffer(in BatchCullingContext ctx)
        {
            return ctx.occlusionBuffer;
        }
    }
}
#endif
