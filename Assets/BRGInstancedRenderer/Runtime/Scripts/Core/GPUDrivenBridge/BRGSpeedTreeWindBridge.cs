// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

#if UNITY_6000_4_OR_NEWER
using WindID = UnityEngine.EntityId;
#else
using WindID = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    public static unsafe class BRGSpeedTreeWindBridge
    {
        public const int kMaxWindParamsCount = (int)SpeedTreeWindParamIndex.MaxWindParamsCount;

        private static SpeedTreeWindParamsBufferIterator s_iterTemplate;
        private static SpeedTreeWindParamsBufferIterator s_iterBatch;
        private static bool s_initialized;

        private static void EnsureInitialized()
        {
            if (s_initialized) return;
            for (int i = 0; i < kMaxWindParamsCount; i++)
            {
                s_iterTemplate.uintParamOffsets[i] = i * 4;
                s_iterBatch.uintParamOffsets[i] = i * 4;
            }
            s_iterTemplate.uintStride = kMaxWindParamsCount * 4;
            s_iterTemplate.elementOffset = 0;
            s_iterTemplate.elementsCount = 1;

            // batch strides over the full cur+hist slot, in uints
            s_iterBatch.uintStride = kMaxWindParamsCount * 2 * 4;
            s_iterBatch.elementOffset = 0;
            s_initialized = true;
        }

        /// computes SpeedTree wind params for a single renderer.
        public static void ComputeWindParams(WindID rendererInstanceID, NativeArray<Vector4> output, bool history)
        {
            var ids = new NativeArray<WindID>(1, Allocator.Temp) { [0] = rendererInstanceID };

            ComputeWindParams(ids, output, history);
            ids.Dispose();
        }

        /// computes SpeedTree wind params using a pre-allocated renderer ID array.
        public static void ComputeWindParams(NativeArray<WindID> ids, NativeArray<Vector4> output, bool history)
        {
            if (output.Length < kMaxWindParamsCount)
                throw new ArgumentException($"Output array must have at least {kMaxWindParamsCount} elements, got {output.Length}");

            EnsureInitialized();

            var iter = s_iterTemplate;
            iter.bufferPtr = (IntPtr)output.GetUnsafePtr();

            SpeedTreeWindManager.UpdateWindAndWriteBufferWindParams(ids, iter, history);
        }

        /// computes wind params for a dense batch of slots in one call. ids.Length must equal count,
        /// windBuffer is the full interleaved [cur][hist] region sized to at least count slots.
        public static void ComputeWindParamsBatch(NativeArray<WindID> ids, NativeArray<Vector4> windBuffer, int count, bool history)
        {
            EnsureInitialized();

            var iter = s_iterBatch;
            iter.elementsCount = count;
            var basePtr = (Vector4*)windBuffer.GetUnsafePtr();
            iter.bufferPtr = (IntPtr)(history ? basePtr + kMaxWindParamsCount : basePtr);

            SpeedTreeWindManager.UpdateWindAndWriteBufferWindParams(ids, iter, history);
        }
    }
}
#endif
