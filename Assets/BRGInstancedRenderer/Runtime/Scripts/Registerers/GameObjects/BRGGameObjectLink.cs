// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

#if UNITY_6000_3_OR_NEWER
using LinkId = UnityEngine.EntityId;
#else
using LinkId = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    // notifies the owning BRGGameObjectGroup on destroy and tracks InstanceLinks
    [AddComponentMenu("BRG Instanced Renderer/BRG GameObject Link")]
    [ExecuteAlways, DisallowMultipleComponent]
    public class BRGGameObjectLink : MonoBehaviour
    {
        static readonly Dictionary<LinkId, InstanceLink> s_instanceMap = new();
        static NativeArray<int2> s_gatherPairs;
#if UNITY_6000_3_OR_NEWER
        LinkId InstanceMapKey => GetEntityId();
#else
        LinkId InstanceMapKey => GetInstanceID();
#endif

        [SerializeField, HideInInspector] BRGGameObjectGroup _group;
        InstanceLink _instanceLink = InstanceLink.Invalid;
        [SerializeField, HideInInspector] int _globalProtoIndex = -1;

        public BRGGameObjectGroup Group
        {
            get => _group;
            set => _group = value;
        }

        public InstanceLink InstanceLink
        {
            get => _instanceLink;
            internal set
            {
                // unregister old
                if (_instanceLink.IsValid)
                    s_instanceMap.Remove(InstanceMapKey);

                _instanceLink = value;

                // register new
                if (_instanceLink.IsValid)
                    s_instanceMap[InstanceMapKey] = _instanceLink;

                SyncTransformTracking();
            }
        }

        public int GlobalProtoIndex
        {
            get => _globalProtoIndex;
            internal set => _globalProtoIndex = value;
        }

        public bool ShouldRender => gameObject.activeInHierarchy && enabled;

        void OnEnable()
        {
            bool isClone = false;

            // detect clones from Instantiate (runtime - _instanceLink is memory-copied)
            if (_instanceLink.IsValid && !s_instanceMap.ContainsKey(InstanceMapKey))
            {
                _instanceLink = InstanceLink.Invalid;
                isClone = _group != null;
            }
            // editor duplication does not preserve instance links
            else if (!_instanceLink.IsValid && _group != null)
            {
                isClone = true;
            }

            if (isClone && _group != null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    _group.NotifyCloneCreated(this);
                    return;
                }
#endif
                _group.RegisterClonedInstance(this);
            }

            if (_instanceLink.IsValid && _group != null && _group.IsRegistered)
            {
                _group.Registration.SetEnabledUnsafe(_instanceLink, true);

                // sync position - transform changes while disabled aren't tracked
                var t = transform;
                _group.Registration.StageMove(_instanceLink,
                    (Unity.Mathematics.float3)t.position,
                    (Unity.Mathematics.quaternion)t.rotation,
                    (Unity.Mathematics.float3)t.lossyScale);
            }
        }

        void OnDisable()
        {
            if (!gameObject.scene.isLoaded) return;
            if (_instanceLink.IsValid && _group != null && _group.IsRegistered)
                _group.Registration.SetEnabledUnsafe(_instanceLink, false);
        }

        // the dispatcher collects transforms natively every frame, so only track while links exist
        static void SyncTransformTracking()
            => BRGChangeTracker.TrackTransforms<BRGGameObjectLink>(s_instanceMap.Count > 0);

        // native transform change tracking via ObjectDispatcher
        public static unsafe void TryProcessTransformChanges(ChangeTrackerTransformData changes, BRGRenderer renderer)
        {
            int count = changes.Length;
            if (count == 0) return;

            if (!s_gatherPairs.IsCreated || s_gatherPairs.Length < count)
            {
                s_gatherPairs.DisposeIfCreated();
                s_gatherPairs = new NativeArray<int2>(math.max(count, 256), Allocator.Persistent);
            }

            var ids = (LinkId*)changes.transformedIDs.GetUnsafeReadOnlyPtr();
            var pairs = (int2*)s_gatherPairs.GetUnsafePtr();

            int matched = 0;
            for (int i = 0; i < count; i++)
                if (s_instanceMap.TryGetValue(ids[i], out InstanceLink link))
                    pairs[matched++] = new int2(i, link.GlobalBRGSlotIndex);

            renderer.StageTRSPatchesFromMatrices(changes.localToWorldMatrices, s_gatherPairs, matched);
        }

        void OnDestroy()
        {
            bool runtimeClone = _group != null && _group.UntrackInstanceLink(this);
            if (_instanceLink.IsValid)
            {
                s_instanceMap.Remove(InstanceMapKey);
                SyncTransformTracking();

                // free the BRG slot
                if (gameObject.scene.isLoaded && _group != null && _group.IsRegistered)
                    _group.Registration.RemoveUnsafe(_instanceLink);
            }

            if (!gameObject.scene.isLoaded) return;
            if (!runtimeClone && _group != null && _group.IsRegistered)
                _group.NotifyInstanceDestroyed(this);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ClearStaticState()
        {
            s_instanceMap.Clear();
            DisposeStaticScratch();
            SyncTransformTracking();
        }

        internal static void DisposeStaticScratch()
        {
            s_gatherPairs.DisposeIfCreated();
        }

#if UNITY_EDITOR
        // native renderer change tracking via ObjectDispatcher - notifies group on mesh/material change
        public static void TryProcessRendererChanges(ChangeTrackerTypeData changes)
        {
            HashSet<BRGGameObjectGroup> dirtyGroups = null;
            for (int i = 0; i < changes.Length; i++)
            {
                var mr = changes.changed[i] as MeshRenderer;
                if (mr == null) continue;

                if (!mr.TryGetComponent<BRGGameObjectLink>(out var link) || link._group == null || !link._group.IsRegistered) continue;

                dirtyGroups ??= new HashSet<BRGGameObjectGroup>();
                dirtyGroups.Add(link._group);
            }
            if (dirtyGroups != null)
                foreach (var group in dirtyGroups)
                    group.NotifySourceChanged();
        }
#endif
    }
}

