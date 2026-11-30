// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using UnityEngine;

namespace BRGInstancedRenderer
{
    /// <summary>
    /// groups prototypes for shared LOD-bias, density and shadow control. prototypes reference one of
    /// these. lodBias / density / forceDisableShadows are tuned at runtime via SetLodBias / SetDensity /
    /// SetShadowsEnabled and reset to defaults each session; the shadow settings below are authored and persist.
    /// </summary>
    [CreateAssetMenu(fileName = "PrototypeGroup", menuName = "BRG Instanced Renderer/Prototype Group")]
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public class BRGPrototypeGroup : ScriptableObject
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-prototype-group.html";
#endif

        [NonSerialized] public float lodBias = 1f;
        [NonSerialized] public float density = 1f;
        [NonSerialized] public bool forceDisableShadows = false;

        [Tooltip("Drop shadow casters in this group once their bounds leave the camera frustum. " +
                 "Lossy: geometry outside the view stops casting shadows into it, most visible at low sun " +
                 "angles and when the camera rotates quickly. Trades shadow correctness for a large cut in " +
                 "shadow culling and rasterization work.")]
        public bool useImproperShadowFrustumCulling = false;

        [Tooltip("Metres each camera frustum plane is pushed outward before the test, so casters just " +
                 "off-screen still cast. Raise this if shadows pop in at the screen edge.")]
        [Min(0f)]
        public float improperShadowFrustumPadding = 10f;

        [Tooltip("Add caster bounds testing to directional shadow occlusion in this group. " +
                 "Requires Shadow Caster Occlusion in the renderer config. Culls more instances, " +
                 "but hidden casters can lose shadows that are still visible.")]
        public bool useLossyShadowOcclusionCulling = false;

        [Tooltip("Larger caster bounds reduce false culls from lossy shadow occlusion.")]
        [Min(1f)]
        public float lossyShadowOcclusionCullingBoundsSizeMultiplier = 1f;

        [Tooltip("Stop prototypes in this group casting shadows past a distance from the camera. " +
                 "Also drops casters beyond that distance whose shadows would still reach into view, " +
                 "so very long shadows from far geometry disappear.")]
        public bool useShadowCasterDistanceCulling = false;

        [Tooltip("Take the distance from what the pipeline actually renders shadows to, instead of the " +
                 "value below. Tracks the project's shadow settings, so it never goes stale.")]
        public bool useSceneShadowDistance = true;

        [Tooltip("Maximum shadow distance for every prototype in this group. " +
                 "Limits how far shadows render, saving GPU work for small details.")]
        [Min(0.01f)]
        public float maxShadowDistance = 80f;

        // no EffectiveMaxShadowDistance here on purpose: the scene case resolves per view, so a single
        // float cannot express it. BRGRenderer.GroupMaxShadowDistance is the resolver

        /// <summary>set LOD bias for every prototype in this group. above 1 holds finer LODs longer, below 1 drops sooner. applies live.</summary>
        public void SetLodBias(float value)
        {
            lodBias = Mathf.Max(0f, value);
            // guard avoids spinning up the renderer just to set a value; it re-reads on registration anyway
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupChanged(this);
        }

        /// <summary>set density (0-1) for every prototype in this group. 1 = full, 0 = all culled. applies live.</summary>
        public void SetDensity(float value)
        {
            density = Mathf.Clamp01(value);
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupChanged(this);
        }

        /// <summary>toggle shadow casting for every prototype in this group. when disabled they follow their source shadow
        /// casting mode again. triggers a batch rebuild, so use for infrequent changes (e.g. a settings menu), not per frame.</summary>
        public void SetShadowsEnabled(bool enabled)
        {
            forceDisableShadows = !enabled;
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupShadowChanged(this);
        }

        /// <summary>drop shadow casters in this group once their bounds leave the camera frustum. lossy: off-screen
        /// geometry stops casting into view, worst at low sun angles and under fast camera rotation. padding pushes
        /// each frustum plane outward by that many metres so casters just off-screen still cast. applies live.</summary>
        public void SetImproperShadowFrustumCulling(bool enabled, float? padding = null)
        {
            useImproperShadowFrustumCulling = enabled;
            // only written when supplied, so toggling off and on keeps the authored padding
            if (padding.HasValue) improperShadowFrustumPadding = Mathf.Max(0f, padding.Value);
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupImproperShadowFrustumChanged(this);
        }

        /// <summary>use caster bounds for directional shadow occlusion. hidden casters can lose visible shadows. applies live.</summary>
        public void SetLossyShadowOcclusionCulling(bool enabled, float? boundsSizeMultiplier = null)
        {
            useLossyShadowOcclusionCulling = enabled;
            if (boundsSizeMultiplier.HasValue)
                lossyShadowOcclusionCullingBoundsSizeMultiplier = boundsSizeMultiplier.Value;
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupChanged(this);
        }

        /// <summary>turn shadow caster distance culling on or off for every prototype in this group, leaving the
        /// authored distance and scene-distance choice alone. re-derives every active chunk, so use for infrequent
        /// changes (e.g. a settings menu), not per frame.</summary>
        public void SetShadowCasterDistanceCulling(bool enabled)
        {
            useShadowCasterDistanceCulling = enabled;
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupShadowDistanceChanged(this);
        }

        /// <summary>set an explicit shadow caster distance in metres from the camera, and stop following the scene
        /// shadow distance. pass useScene: true to follow the pipeline's shadow distance instead, in which case
        /// distance is ignored. enables distance culling either way.</summary>
        public void SetMaxShadowDistance(float distance, bool useScene = false)
        {
            useShadowCasterDistanceCulling = true;
            useSceneShadowDistance = useScene;
            if (!useScene) maxShadowDistance = Mathf.Max(0.01f, distance);
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.NotifyGroupShadowDistanceChanged(this);
        }

#if UNITY_EDITOR
        private bool _prevUseImproperShadowFrustumCulling;
        private float _prevImproperShadowFrustumPadding;
        private bool _prevUseLossyShadowOcclusionCulling;
        private float _prevLossyShadowOcclusionCullingBoundsSizeMultiplier;
        private bool _prevUseShadowCasterDistanceCulling;
        private bool _prevUseSceneShadowDistance;
        private float _prevMaxShadowDistance;

        // skip no-op validates from inspector edits
        private void OnValidate()
        {
            if (BRGRenderer.HasInstance)
            {
                if (_prevUseImproperShadowFrustumCulling != useImproperShadowFrustumCulling
                    || _prevImproperShadowFrustumPadding != improperShadowFrustumPadding)
                    BRGRenderer.Instance.NotifyGroupImproperShadowFrustumChanged(this);

                if (_prevUseLossyShadowOcclusionCulling != useLossyShadowOcclusionCulling
                    || _prevLossyShadowOcclusionCullingBoundsSizeMultiplier != lossyShadowOcclusionCullingBoundsSizeMultiplier)
                    BRGRenderer.Instance.NotifyGroupChanged(this);

                if (_prevUseShadowCasterDistanceCulling != useShadowCasterDistanceCulling
                    || _prevUseSceneShadowDistance != useSceneShadowDistance
                    || _prevMaxShadowDistance != maxShadowDistance)
                    BRGRenderer.Instance.NotifyGroupShadowDistanceChanged(this);
            }
            CachePrevValues();
        }

        private void CachePrevValues()
        {
            _prevUseImproperShadowFrustumCulling = useImproperShadowFrustumCulling;
            _prevImproperShadowFrustumPadding = improperShadowFrustumPadding;
            _prevUseLossyShadowOcclusionCulling = useLossyShadowOcclusionCulling;
            _prevLossyShadowOcclusionCullingBoundsSizeMultiplier = lossyShadowOcclusionCullingBoundsSizeMultiplier;
            _prevUseShadowCasterDistanceCulling = useShadowCasterDistanceCulling;
            _prevUseSceneShadowDistance = useSceneShadowDistance;
            _prevMaxShadowDistance = maxShadowDistance;
        }

        private void OnEnable() => CachePrevValues();
#endif
    }
}
