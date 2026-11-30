#if !UNITY_SERVER
using System;
using Unity.Collections;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace BRGInstancedRenderer
{
    public struct ChangeTrackerTransformData : IDisposable
    {
        TransformDispatchData m_Data;
        internal ChangeTrackerTransformData(TransformDispatchData d) => m_Data = d;

#if UNITY_6000_3_OR_NEWER
        public NativeArray<EntityId> transformedIDs => m_Data.transformedID;
#else
        public NativeArray<int> transformedIDs => m_Data.transformedID.Reinterpret<int>();
#endif
        public NativeArray<Matrix4x4> localToWorldMatrices => m_Data.localToWorldMatrices;
        public NativeArray<Vector3> positions => m_Data.positions;
        public NativeArray<Quaternion> rotations => m_Data.rotations;
        public NativeArray<Vector3> scales => m_Data.scales;
        public int Length => m_Data.transformedID.Length;
        public void Dispose() => m_Data.Dispose();
    }

    public struct ChangeTrackerTypeData : IDisposable
    {
        TypeDispatchData m_Data;
        internal ChangeTrackerTypeData(TypeDispatchData d) => m_Data = d;

        public UnityEngine.Object[] changed => m_Data.changed;
#if UNITY_6000_3_OR_NEWER
        public NativeArray<EntityId> changedIDs => m_Data.changedID;
        public NativeArray<EntityId> destroyedIDs => m_Data.destroyedID;
#else
        public NativeArray<int> changedIDs => m_Data.changedID.Reinterpret<int>();
        public NativeArray<int> destroyedIDs => m_Data.destroyedID.Reinterpret<int>();
#endif
        public int Length => m_Data.changedID.Length;
        public void Dispose() => m_Data.Dispose();
    }

    public static class BRGChangeTracker
    {
        static ObjectDispatcher s_Dispatcher;

        // one GlobalTRS type at a time. requested outlives Initialize/Dispose, applied does not
        static Type s_requestedTransformType;
        static Type s_appliedTransformType;

        static readonly Action<TransformDispatchData> s_transformBridge = InvokeTransformCallback;
        static Action<ChangeTrackerTransformData> s_transformCallback;

        public static bool IsInitialized => s_Dispatcher != null;
        public static bool TransformTrackingActive => s_appliedTransformType != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticState()
        {
            Dispose();
            s_requestedTransformType = null;
        }

        public static void Initialize()
        {
            s_Dispatcher = new ObjectDispatcher();
            ApplyTransformTracking();
        }

        // pass false to stop native collection until a tracked component re-enables it
        public static void TrackTransforms<T>(bool enabled = true) where T : UnityEngine.Object
        {
            s_requestedTransformType = enabled ? typeof(T) : null;
            ApplyTransformTracking();
        }

        // requests before Initialize() stay pending, so registration order does not matter
        static void ApplyTransformTracking()
        {
            if (s_Dispatcher == null || s_appliedTransformType == s_requestedTransformType) return;

            if (s_appliedTransformType != null)
                s_Dispatcher.DisableTransformTracking(
                    ObjectDispatcher.TransformTrackingType.GlobalTRS, s_appliedTransformType);

            if (s_requestedTransformType != null)
                s_Dispatcher.EnableTransformTracking(
                    ObjectDispatcher.TransformTrackingType.GlobalTRS, s_requestedTransformType);

            s_appliedTransformType = s_requestedTransformType;
        }

        public static void TrackType<T>() where T : UnityEngine.Object
        {
            if (s_Dispatcher == null) return;
            s_Dispatcher.EnableTypeTracking(typeof(T));
        }

        public static ChangeTrackerTransformData GetTransformChanges<T>(
            Allocator alloc) where T : UnityEngine.Object
        {
            if (s_Dispatcher == null) return default;
            return new(s_Dispatcher.GetTransformChangesAndClear(
                typeof(T), ObjectDispatcher.TransformTrackingType.GlobalTRS, alloc));
        }

        /// <summary>Drains transform changes without copying them. The arrays alias native memory
        /// and are only valid inside the callback.</summary>
        public static void DispatchTransformChanges<T>(
            Action<ChangeTrackerTransformData> callback) where T : UnityEngine.Object
        {
            if (s_Dispatcher == null) return;
            s_transformCallback = callback;
            try
            {
                s_Dispatcher.DispatchTransformChangesAndClear(
                    typeof(T), ObjectDispatcher.TransformTrackingType.GlobalTRS, s_transformBridge);
            }
            finally
            {
                s_transformCallback = null;
            }
        }

        static void InvokeTransformCallback(TransformDispatchData d)
            => s_transformCallback(new ChangeTrackerTransformData(d));

        public static ChangeTrackerTypeData GetTypeChanges<T>(
            Allocator alloc) where T : UnityEngine.Object
        {
            if (s_Dispatcher == null) return default;
            return new(s_Dispatcher.GetTypeChangesAndClear(typeof(T), alloc));
        }

        public static void Dispose()
        {
            s_Dispatcher?.Dispose();
            s_Dispatcher = null;
            s_appliedTransformType = null;
            s_transformCallback = null;
        }
    }
}
#endif
