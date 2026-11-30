// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using UnityEngine;

namespace BRGInstancedRenderer
{
    [AddComponentMenu("BRG Instanced Renderer/BRG Camera Settings")]
    [RequireComponent(typeof(Camera))]
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public class BRGCameraSettings : MonoBehaviour
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-camera-settings.html";
#endif
        [Tooltip("Exclude this camera from rendering BRGIR instances")]
        public bool ExcludeFromRendering;

        [Range(0.01f, 10f)]
        [Tooltip("LOD bias multiplier for this camera. Higher = higher quality LODs at greater distance. " +
                 "Combined with QualitySettings.lodBias and BRGRenderer.LodBias. Default 1.0.")]
        public float lodBiasMultiplier = 1.0f;

        public Camera Camera { get; private set; }

        private static readonly List<BRGCameraSettings> s_activeInstances = new();
        public static IReadOnlyList<BRGCameraSettings> ActiveInstances => s_activeInstances;

        public static bool IsExcluded(Camera camera) =>
            camera != null && camera.TryGetComponent<BRGCameraSettings>(out var s)
            && s.enabled && s.ExcludeFromRendering;

        private void OnEnable()
        {
            Camera = GetComponent<Camera>();
            s_activeInstances.Add(this);
        }
        private void OnDisable() => s_activeInstances.Remove(this);

        public void SnapCrossfade()
        {
            if (BRGRenderer.HasInstance)
                BRGRenderer.Instance.SnapCrossfadeState(Camera);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => s_activeInstances.Clear();
    }
}
