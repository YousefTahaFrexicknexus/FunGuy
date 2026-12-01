#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// A05 isolated Play Mode indirect-light readback, never a gameplay setting.
/// The shader renders either the native APV irradiance or ambient SH at the
/// same positions without touching a pipeline, static flag or baked asset.
/// </summary>
public static class FunGuyA05ProbeIrradianceQA
{
    const string ScenePath = "Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenCanopy_FreshBake.unity";
    const string GreenGroundScenePath = "Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GreenGround_FreshBake.unity";
    const string PipelinePath = "Assets/Settings/PC_RPAsset.asset";
    const string ShaderName = "Hidden/FunGuy/APVTrial/A05_ProbeIrradianceDebug";
    const string OutputPath = "work/authored-course-phase8-20261113/A05_spring_pilot_bake/v10_stabilized_irradiance_QA";
    const string SpatialOutputPath = "work/authored-course-phase8-20261113/A05_spring_pilot_bake/v14_green_ground_irradiance_map";
    static readonly Vector3 CameraPosition = new Vector3(4.3f, 9.07f, 804.46f);
    static readonly Vector3 CameraTarget = new Vector3(3.8f, 2.0f, 823.0f);

    [MenuItem("Tools/FunGuy/Authored Course/APV/A05 Capture Irradiance QA (Play Mode)")]
    static void Capture()
    {
        Scene scene = SceneManager.GetActiveScene();
        UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
        if (!Application.isPlaying || scene.path != ScenePath || scene.isDirty ||
            QualitySettings.renderPipeline != pipeline || GraphicsSettings.currentRenderPipeline != pipeline ||
            AdaptiveProbeVolumes.isRunning || !ProbeReferenceVolume.instance.DataHasBeenLoaded())
        {
            throw new InvalidOperationException("A05 irradiance QA requires clean isolated Spring Play Mode with loaded APV and source PC pipeline.");
        }

        Shader shader = Shader.Find(ShaderName);
        GameObject cameraObject = GameObject.Find("Camera");
        Camera camera = cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
        if (shader == null || !shader.isSupported || camera == null ||
            GameObject.Find("A05_IrradianceQA_TemporarySphere") != null)
        {
            throw new InvalidOperationException("A05 irradiance shader, camera or temporary object preflight failed.");
        }

        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../" + OutputPath));
        string[] names = { "A05_APV_1.png", "A05_APV_Repeat.png", "A05_AmbientSH.png", "A05_AmbientSH_Repeat.png", "A05_APV_2.png", "A05_APV_3.png", "A05_GainControl.png" };
        foreach (string name in names)
        {
            if (File.Exists(Path.Combine(output, name)))
                throw new InvalidOperationException("A05 output already exists: " + name + ". Do not overwrite an earlier test.");
        }
        Directory.CreateDirectory(output);

        Vector3 originalPosition = camera.transform.position;
        Quaternion originalRotation = camera.transform.rotation;
        RenderTexture originalActive = RenderTexture.active;
        RenderTexture originalTarget = camera.targetTexture;
        bool originalCameraEnabled = camera.enabled;
        GameObject sphere = null;
        Material material = null;
        RenderTexture target = null;
        Texture2D readback = null;

        try
        {
            sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "A05_IrradianceQA_TemporarySphere";
            sphere.hideFlags = HideFlags.DontSave;
            sphere.transform.position = new Vector3(3.8f, 3.0f, 816.0f);
            sphere.transform.localScale = Vector3.one * 2.2f;
            sphere.GetComponent<Collider>().enabled = false;

            material = new Material(shader);
            material.name = "A05_Transient_APV_vs_AmbientSH";
            material.hideFlags = HideFlags.DontSave;
            material.SetFloat("_Gain", 1f);
            material.SetFloat("_ShowAPV", 1f);

            MeshRenderer renderer = sphere.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.receiveShadows = false;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            camera.transform.position = CameraPosition;
            camera.transform.LookAt(CameraTarget);
            target = new RenderTexture(640, 354, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.Create();
            readback = new Texture2D(640, 354, TextureFormat.RGBA32, false);
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
                throw new InvalidOperationException("URP does not support direct A05 single-camera render requests.");

            var evidence = new StringBuilder();
            evidence.AppendLine("A05 isolated irradiance diagnostic — NOT a Frog gameplay validation");
            evidence.AppendLine("scene=" + scene.path + " frame=" + Time.frameCount + " time=" + Time.time);
            evidence.AppendLine("camera=" + CameraPosition + " target=" + CameraTarget);
            evidence.AppendLine("sphere=(3.8,3,816) scale=2.2, no collision/shadows, APV loaded");
            evidence.AppendLine("shader=" + shader.name + " pipeline=" + pipeline.name);
            CaptureFrame("A05_APV_1.png", 1f, 1f);
            CaptureFrame("A05_APV_Repeat.png", 1f, 1f);
            CaptureFrame("A05_AmbientSH.png", 0f, 1f);
            CaptureFrame("A05_AmbientSH_Repeat.png", 0f, 1f);
            CaptureFrame("A05_APV_2.png", 1f, 1f);
            CaptureFrame("A05_APV_3.png", 1f, 1f);
            CaptureFrame("A05_GainControl.png", 1f, 2f);
            File.WriteAllText(Path.Combine(output, "capture_status.txt"), evidence.ToString());
            Debug.Log("[A05] Indirect irradiance test images and capture hashes: " + output);

            void CaptureFrame(string name, float apv, float gain)
            {
                material.SetFloat("_ShowAPV", apv);
                material.SetFloat("_Gain", gain);
                // A render request is synchronous, but APV GPU bindings,
                // shader variants and per-camera history may need priming.
                // Require subsequent same-state renders to agree.
                for (int warmup = 0; warmup < 8; warmup++)
                    RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                readback.Apply();
                byte[] png = readback.EncodeToPNG();
                File.WriteAllBytes(Path.Combine(output, name), png);
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "");
                    evidence.AppendLine(name + " APV=" + apv + " gain=" + gain + " sha256=" + hash);
                }
            }
        }
        finally
        {
            RenderTexture.active = originalActive;
            camera.transform.position = originalPosition;
            camera.transform.rotation = originalRotation;
            camera.targetTexture = originalTarget;
            camera.enabled = originalCameraEnabled;
            if (readback != null) UnityEngine.Object.Destroy(readback);
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
            if (sphere != null) UnityEngine.Object.Destroy(sphere);
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }

    [MenuItem("Tools/FunGuy/Authored Course/APV/A05 Map Spring Irradiance (Play Mode)")]
    static void CaptureSpatialMap()
    {
        Scene scene = SceneManager.GetActiveScene();
        UniversalRenderPipelineAsset pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
        if (!Application.isPlaying || (scene.path != ScenePath && scene.path != GreenGroundScenePath) || scene.isDirty ||
            QualitySettings.renderPipeline != pipeline || GraphicsSettings.currentRenderPipeline != pipeline ||
            AdaptiveProbeVolumes.isRunning || !ProbeReferenceVolume.instance.DataHasBeenLoaded())
            throw new InvalidOperationException("A05 spatial map requires the clean fresh Spring Play scene with loaded APV.");

        Shader shader = Shader.Find(ShaderName);
        GameObject cameraObject = GameObject.Find("Camera");
        Camera camera = cameraObject != null ? cameraObject.GetComponent<Camera>() : null;
        if (shader == null || !shader.isSupported || camera == null)
            throw new InvalidOperationException("Missing A05 irradiance shader or Game camera.");

        string output = Path.GetFullPath(Path.Combine(Application.dataPath, "../" + SpatialOutputPath));
        if (Directory.Exists(output))
            throw new InvalidOperationException("A05 spatial output already exists; refusing overwrite.");
        Directory.CreateDirectory(output);

        string[] tags = { "LanePad", "LeftGrass", "RightGrass", "SpringSeam" };
        Vector3[] positions =
        {
            new Vector3(3.8f, 3.0f, 816.0f),
            new Vector3(-24.0f, 6.0f, 817.0f),
            new Vector3(22.0f, 6.0f, 826.0f),
            new Vector3(3.8f, 3.0f, 850.0f)
        };

        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        int oldMask = camera.cullingMask;
        CameraClearFlags oldClearFlags = camera.clearFlags;
        Color oldBackground = camera.backgroundColor;
        RenderTexture oldActive = RenderTexture.active;
        RenderTexture oldTarget = camera.targetTexture;
        GameObject sphere = null;
        Material material = null;
        RenderTexture target = null;
        Texture2D readback = null;

        try
        {
            sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = "A05_TemporarySpatialProbeControl";
            sphere.hideFlags = HideFlags.DontSave;
            sphere.layer = 2; // Built-in Ignore Raycast layer, capture only the probe sphere.
            sphere.GetComponent<Collider>().enabled = false;
            sphere.transform.localScale = Vector3.one * 2.2f;
            material = new Material(shader);
            material.name = "A05_TemporarySpatialProbeMaterial";
            material.hideFlags = HideFlags.DontSave;
            material.SetFloat("_Gain", 1f);
            MeshRenderer renderer = sphere.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            camera.cullingMask = 1 << sphere.layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            target = new RenderTexture(640, 354, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            target.Create();
            readback = new Texture2D(640, 354, TextureFormat.RGBA32, false);
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request))
                throw new InvalidOperationException("URP SingleCameraRequest is unsupported.");

            var csv = new StringBuilder();
            csv.AppendLine("tag,x,y,z,mode,centerR,centerG,centerB,centerA,sha256");
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 position = positions[i];
                sphere.transform.position = position;
                camera.transform.position = position + new Vector3(0.5f, 6.07f, -11.54f);
                camera.transform.LookAt(position);
                CaptureOne(tags[i], position, "APV", 1f);
                CaptureOne(tags[i], position, "AmbientSH", 0f);
                CaptureOne(tags[i], position, "APV_Repeat", 1f);
            }

            File.WriteAllText(Path.Combine(output, "spatial_irradiance.csv"), csv.ToString());
            Debug.Log("[A05] Isolated spatial GI map written: " + output);

            void CaptureOne(string tag, Vector3 position, string mode, float showAPV)
            {
                material.SetFloat("_ShowAPV", showAPV);
                for (int i = 0; i < 8; i++)
                    RenderPipeline.SubmitRenderRequest(camera, request);
                RenderPipeline.SubmitRenderRequest(camera, request);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, 640, 354), 0, 0);
                readback.Apply();
                byte[] png = readback.EncodeToPNG();
                File.WriteAllBytes(Path.Combine(output, tag + "_" + mode + ".png"), png);
                Color32 center = readback.GetPixel(320, 177);
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(png)).Replace("-", "");
                    csv.AppendLine(tag + "," + position.x + "," + position.y + "," + position.z +
                        "," + mode + "," + center.r + "," + center.g + "," + center.b + "," + center.a + "," + hash);
                }
            }
        }
        finally
        {
            RenderTexture.active = oldActive;
            camera.cullingMask = oldMask;
            camera.clearFlags = oldClearFlags;
            camera.backgroundColor = oldBackground;
            camera.transform.position = oldPosition;
            camera.transform.rotation = oldRotation;
            camera.targetTexture = oldTarget;
            if (readback != null) UnityEngine.Object.Destroy(readback);
            if (target != null)
            {
                target.Release();
                UnityEngine.Object.Destroy(target);
            }
            if (sphere != null) UnityEngine.Object.Destroy(sphere);
            if (material != null) UnityEngine.Object.Destroy(material);
        }
    }
}
#endif
