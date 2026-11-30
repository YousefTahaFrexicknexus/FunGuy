// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Unity.CompilationPipeline.Common.Diagnostics;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace BRGInstancedRenderer.CodeGen
{
    public sealed class HDRPDepthPrepassILPostProcessor : ILPostProcessor
    {
        private const string TargetAssembly = "Unity.RenderPipelines.HighDefinition.Runtime";
        private const string PipelineType = "UnityEngine.Rendering.HighDefinition.HDRenderPipeline";
        private const string CameraType = "UnityEngine.Rendering.HighDefinition.HDCamera";
        private const string GraphType = "UnityEngine.Rendering.RenderGraphModule.RenderGraph";
        private const string TextureType = "UnityEngine.Rendering.RenderGraphModule.TextureHandle";
        private const string BridgeAssembly = "Unity.RenderPipelines.GPUDriven.Runtime";
        private const string BridgeType = "BRGInstancedRenderer.BRGHDRPDepthPrepassBridge";
        private const string MarkerName = "BRGIRDepthPrepassHookVersion";
        private const int HookVersion = 1;
        private const string NativeMarkerName = "BRGIRNativeRetestHookVersion";
        private const int NativeHookVersion = 4;
        private const string XRPassHelperName = "BRGIRGetXRPass";
        private const string XRViewsHelperName = "BRGIRGetXRViewConstants";
        private const string CameraMarkerName = "BRGIRCameraCullingHookVersion";
        private const string CameraHelperName = "BRGIRBeginCameraRendering";
        private const string CameraContextType = BridgeType + "/CameraCullingContext";
        private const string ShadowMarkerName = "BRGIRShadowCullingHookVersion";
        private const string ShadowHelperName = "BRGIRCullShadowCasters";

        public override ILPostProcessor GetInstance() => new HDRPDepthPrepassILPostProcessor();

        public override bool WillProcess(ICompiledAssembly compiledAssembly) =>
            compiledAssembly.Name == TargetAssembly && !compiledAssembly.Defines.Contains("UNITY_SERVER");

        public override ILPostProcessResult Process(ICompiledAssembly compiledAssembly)
        {
            if (!WillProcess(compiledAssembly)) return null;
            try
            {
                using (var resolver = new CodeGenHelpers.ReferenceResolver(compiledAssembly.References))
                {
                    using (var assembly = CodeGenHelpers.Read(compiledAssembly, resolver))
                    {
                        var module = assembly.MainModule;
                        var pipeline = module.GetType(PipelineType);
                        if (pipeline == null) return Unchanged("HDRenderPipeline was not found.");
                        var methods = pipeline.Methods.Where(m => m.Name == "RenderPrepass").ToArray();
                        if (methods.Length != 1 || !methods[0].HasBody)
                            return Unchanged("RenderPrepass has an unsupported signature or overload.");
                        var method = methods[0];
                        var calls = method.Body.Instructions.Where(IsBridgeCall).ToArray();
                        var marker = pipeline.Fields.FirstOrDefault(f => f.Name == MarkerName);
                        var nativeMarker = pipeline.Fields.FirstOrDefault(f => f.Name == NativeMarkerName);
                        bool legacy = pipeline.Events.Any(e => e.Name == "OnAfterDepthPrepass")
                            || pipeline.Fields.Any(f => f.Name == "OnAfterDepthPrepass")
                            || method.Body.Instructions.Any(i => i.Operand is FieldReference field
                                && field.DeclaringType.FullName == PipelineType && field.Name == "OnAfterDepthPrepass");
                        if (legacy && calls.Length == 0 && marker == null)
                            return Unchanged("The manual depth prepass patch is no longer necessary. " +
                                "The depth prepass hook is now added automatically during compilation. " +
                                "Un-embed the HDRP package to revert it; the [BRG HDRP] error in the Console lists the steps.");
                        bool depthInstalled = !legacy && calls.Length == 1 && marker != null && marker.IsLiteral
                            && marker.FieldType.FullName == "System.Int32" && Equals(marker.Constant, HookVersion)
                            && NativeRetestInstalled(pipeline, nativeMarker);
                        bool cameraInstalled = CameraCullingInstalled(pipeline);
                        bool shadowInstalled = ShadowCullingInstalled(pipeline);
                        if (depthInstalled && cameraInstalled && shadowInstalled) return null;
                        if (!depthInstalled && (legacy || calls.Length != 0 || marker != null || nativeMarker != null))
                            return Unchanged("An incomplete or conflicting depth-prepass hook was found.");

                        Instruction insertion = null;
                        ParameterDefinition graph = null, camera = null;
                        VariableDefinition output = null;
                        FieldReference depthField = null;
                        string reason;
                        if (!depthInstalled)
                        {
                            method.Body.SimplifyMacros();
                            if (!TryFindInsertion(method, out insertion, out graph, out camera,
                                out output, out depthField, out reason)) return Unchanged(reason);
                        }

                        var bridgeReference = module.AssemblyReferences.FirstOrDefault(r => r.Name == BridgeAssembly);
                        if (bridgeReference == null) return Unchanged("HDRP does not reference the GPUDriven bridge assembly.");
                        var bridge = resolver.Resolve(bridgeReference).MainModule.GetType(BridgeType);
                        var invoke = bridge?.Methods.SingleOrDefault(m => m.Name == "Invoke" && m.IsPublic && m.IsStatic
                            && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 3
                            && m.Parameters[0].ParameterType.FullName == GraphType
                            && m.Parameters[1].ParameterType.FullName == "System.Object"
                            && m.Parameters[2].ParameterType.FullName == TextureType);
                        if (bridge == null || !bridge.IsPublic || invoke == null)
                            return Unchanged("The GPUDriven depth-prepass bridge is missing or incompatible.");

                        NativePlan nativePlan = null;
                        if (!depthInstalled && !TryPrepareNativeRetest(method, bridge, graph, camera, output, depthField,
                            out nativePlan, out reason)) return Unchanged(reason);
                        CameraCullingPlan cameraPlan = null;
                        string cameraReason = null;
                        bool cameraReady = !cameraInstalled && TryPrepareCameraCulling(pipeline, bridge, out cameraPlan, out cameraReason);
                        ShadowCullingPlan shadowPlan = null;
                        string shadowReason = null;
                        bool shadowReady = !shadowInstalled && TryPrepareShadowCulling(pipeline, bridge, out shadowPlan, out shadowReason);
                        if (depthInstalled && !cameraReady && !shadowReady) return Unchanged(shadowReason ?? cameraReason);

                        var coreReference = module.AssemblyReferences.FirstOrDefault(r => r.Name == "UnityEngine.CoreModule");
                        if (coreReference == null) return Unchanged("UnityEngine.CoreModule is missing.");
                        var preserve = CodeGenHelpers.FindType(resolver.Resolve(coreReference).MainModule, "UnityEngine.Scripting.PreserveAttribute");
                        var preserveConstructor = preserve?.Methods.SingleOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0);
                        if (preserveConstructor == null) return Unchanged("The Preserve attribute is unavailable.");

                        if (!depthInstalled)
                        {
                            var hook = new[]
                            {
                                Instruction.Create(OpCodes.Ldarg, graph),
                                Instruction.Create(OpCodes.Ldarg, camera),
                                Instruction.Create(OpCodes.Ldloca, output),
                                Instruction.Create(OpCodes.Ldfld, depthField),
                                Instruction.Create(OpCodes.Call, module.ImportReference(invoke)),
                            };
                            InsertBefore(method, insertion, hook);
                            ApplyNativeRetest(module, nativePlan);
                            AddCameraAccessors(pipeline, nativePlan, preserveConstructor);
                            method.Body.OptimizeMacros();
                            CodeGenHelpers.AddMarker(pipeline,MarkerName, HookVersion, preserveConstructor);
                            CodeGenHelpers.AddMarker(pipeline,NativeMarkerName, NativeHookVersion, preserveConstructor);
                        }
                        var diagnostics = new List<DiagnosticMessage>();
                        if (cameraReady)
                        {
                            ApplyCameraCulling(pipeline, cameraPlan);
                            CodeGenHelpers.AddMarker(pipeline,CameraMarkerName, 1, preserveConstructor);
                        }
                        else if (!cameraInstalled) diagnostics.Add(new DiagnosticMessage
                        {
                            DiagnosticType = DiagnosticType.Warning,
                            MessageData = "BRGIR HDRP shadow-distance hook was not installed: " + cameraReason
                                + " BRGIR will use conservative shadow-distance culling.",
                        });
                        if (shadowReady)
                        {
                            ApplyShadowCulling(pipeline, shadowPlan);
                            CodeGenHelpers.AddMarker(pipeline,ShadowMarkerName, 1, preserveConstructor);
                        }
                        else if (!shadowInstalled) diagnostics.Add(new DiagnosticMessage
                        {
                            DiagnosticType = DiagnosticType.Warning,
                            MessageData = "BRGIR HDRP shadow-camera hook was not installed: " + shadowReason
                                + " BRGIR shadow culling will follow the last culled camera when several cameras render.",
                        });

                        return CodeGenHelpers.Write(assembly, diagnostics);
                    }
                }
            }
            catch (Exception error)
            {
                return Unchanged(error.GetType().Name + ": " + error.Message);
            }
        }

        private static void AddCameraAccessors(TypeDefinition pipeline, NativePlan plan, MethodDefinition preserve)
        {
            AddCameraAccessor(pipeline, XRPassHelperName, plan.xrGetter.ReturnType, plan.camera.ParameterType,
                Instruction.Create(OpCodes.Call, plan.xrGetter), preserve);
            AddCameraAccessor(pipeline, XRViewsHelperName, plan.xrViews.FieldType, plan.camera.ParameterType,
                Instruction.Create(OpCodes.Ldfld, plan.xrViews), preserve);
        }

        private static void AddCameraAccessor(TypeDefinition pipeline, string name, TypeReference result,
            TypeReference camera, Instruction read, MethodDefinition preserve)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, result);
            method.Parameters.Add(new ParameterDefinition("camera", ParameterAttributes.None, camera));
            method.CustomAttributes.Add(new CustomAttribute(pipeline.Module.ImportReference(preserve)));
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
            method.Body.Instructions.Add(read);
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
            pipeline.Methods.Add(method);
        }

        private sealed class CameraCullingPlan
        {
            public MethodDefinition method, enter, exit, distance;
            public MethodReference begin;
            public Instruction call;
            public ParameterDefinition parameters;
        }

        private static bool CameraCullingInstalled(TypeDefinition pipeline)
        {
            var marker = pipeline.Fields.FirstOrDefault(f => f.Name == CameraMarkerName);
            var helper = pipeline.Methods.SingleOrDefault(m => m.Name == CameraHelperName);
            var cull = pipeline.Methods.SingleOrDefault(m => m.Name == "TryCull");
            return marker != null && marker.IsPublic && marker.IsLiteral && Equals(marker.Constant, 1)
                && marker.FieldType.FullName == "System.Int32" && helper?.HasBody == true && cull?.HasBody == true
                && helper.Body.ExceptionHandlers.Count == 1
                && helper.Body.ExceptionHandlers[0].HandlerType == ExceptionHandlerType.Finally
                && helper.Body.Instructions.Count(i => IsNativeBridgeCall(i, "BeginCameraCulling")) == 1
                && helper.Body.Instructions.Count(i => IsNativeBridgeCall(i, "EndCameraCulling")) == 1
                && cull.Body.Instructions.Count(i => i.Operand is MethodReference m
                    && m.DeclaringType.FullName == PipelineType && m.Name == CameraHelperName) == 1;
        }

        private static bool TryPrepareCameraCulling(TypeDefinition pipeline, TypeDefinition bridge,
            out CameraCullingPlan plan, out string reason)
        {
            plan = null;
            reason = "TryCull has an unsupported camera callback or culling-parameter layout.";
            if (pipeline.Fields.Any(f => f.Name == CameraMarkerName)
                || pipeline.Methods.Any(m => m.Name == CameraHelperName)) return false;
            var methods = pipeline.Methods.Where(m => m.Name == "TryCull").ToArray();
            if (methods.Length != 1 || !methods[0].IsStatic || !methods[0].HasBody
                || methods[0].ReturnType.FullName != "System.Boolean") return false;
            var method = methods[0];
            method.Body.SimplifyMacros();
            var camera = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == "UnityEngine.Camera");
            var context = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == "UnityEngine.Rendering.ScriptableRenderContext");
            var parameters = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == "UnityEngine.Rendering.ScriptableCullingParameters");
            if (camera == null || context == null || parameters == null) return false;
            var calls = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m
                && m.DeclaringType.FullName == "UnityEngine.Rendering.RenderPipeline" && m.Name == "BeginCameraRendering"
                && !m.HasThis && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 2
                && m.Parameters[0].ParameterType.FullName == context.ParameterType.FullName
                && m.Parameters[1].ParameterType.FullName == camera.ParameterType.FullName).ToArray();
            if (calls.Length != 1) return false;
            var cameraLoad = PreviousCode(calls[0]);
            var contextLoad = PreviousCode(cameraLoad);
            if (cameraLoad?.OpCode != OpCodes.Ldarg || !ReferenceEquals(cameraLoad.Operand, camera)
                || contextLoad?.OpCode != OpCodes.Ldarg || !ReferenceEquals(contextLoad.Operand, context)) return false;
            var nativeCull = method.Body.Instructions.Where(i => i.Operand is MethodReference m
                && m.DeclaringType.FullName == context.ParameterType.FullName && m.Name == "Cull"
                && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == parameters.ParameterType.FullName + "&").ToArray();
            if (nativeCull.Length != 1 || method.Body.Instructions.IndexOf(nativeCull[0]) <= method.Body.Instructions.IndexOf(calls[0])) return false;
            var distance = parameters.ParameterType.Resolve().Methods.SingleOrDefault(m => m.Name == "get_shadowDistance"
                && m.IsPublic && !m.IsStatic && m.ReturnType.FullName == "System.Single" && m.Parameters.Count == 0);
            var enter = BridgeMethod(bridge, "BeginCameraCulling", CameraContextType, "System.Object", "System.Single");
            var exit = BridgeMethod(bridge, "EndCameraCulling", "System.Void", CameraContextType);
            if (distance == null || enter == null || exit == null) return false;
            plan = new CameraCullingPlan { method = method, call = calls[0], parameters = parameters,
                distance = distance, enter = enter, exit = exit, begin = (MethodReference)calls[0].Operand };
            return true;
        }

        private static void ApplyCameraCulling(TypeDefinition pipeline, CameraCullingPlan plan)
        {
            var module = pipeline.Module;
            var helper = new MethodDefinition(CameraHelperName,
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
            helper.Parameters.Add(new ParameterDefinition("context", ParameterAttributes.None, module.ImportReference(plan.begin.Parameters[0].ParameterType)));
            helper.Parameters.Add(new ParameterDefinition("camera", ParameterAttributes.None, module.ImportReference(plan.begin.Parameters[1].ParameterType)));
            helper.Parameters.Add(new ParameterDefinition("shadowDistance", ParameterAttributes.None, module.TypeSystem.Single));
            helper.Body.InitLocals = true;
            var previous = new VariableDefinition(module.ImportReference(plan.enter.ReturnType));
            helper.Body.Variables.Add(previous);
            var il = helper.Body.GetILProcessor();
            il.Append(Instruction.Create(OpCodes.Ldarg_1));
            il.Append(Instruction.Create(OpCodes.Ldarg_2));
            il.Append(Instruction.Create(OpCodes.Call, module.ImportReference(plan.enter)));
            il.Append(Instruction.Create(OpCodes.Stloc, previous));
            var start = Instruction.Create(OpCodes.Ldarg_0);
            var cleanup = Instruction.Create(OpCodes.Ldloc, previous);
            var done = Instruction.Create(OpCodes.Ret);
            il.Append(start);
            il.Append(Instruction.Create(OpCodes.Ldarg_1));
            il.Append(Instruction.Create(OpCodes.Call, module.ImportReference(plan.begin)));
            il.Append(Instruction.Create(OpCodes.Leave, done));
            il.Append(cleanup);
            il.Append(Instruction.Create(OpCodes.Call, module.ImportReference(plan.exit)));
            il.Append(Instruction.Create(OpCodes.Endfinally));
            il.Append(done);
            helper.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
            {
                TryStart = start, TryEnd = cleanup, HandlerStart = cleanup, HandlerEnd = done,
            });
            pipeline.Methods.Add(helper);
            InsertBefore(plan.method, plan.call, new[]
            {
                Instruction.Create(OpCodes.Ldarga, plan.parameters),
                Instruction.Create(OpCodes.Call, module.ImportReference(plan.distance)),
            });
            plan.call.Operand = helper;
            plan.method.Body.OptimizeMacros();
            helper.Body.OptimizeMacros();
        }

        private sealed class ShadowCullingPlan
        {
            public MethodDefinition method, enter, exit;
            public MethodReference cull;
            public Instruction call;
            public ParameterDefinition camera;
        }

        private static bool ShadowCullingInstalled(TypeDefinition pipeline)
        {
            var marker = pipeline.Fields.FirstOrDefault(f => f.Name == ShadowMarkerName);
            var helper = pipeline.Methods.SingleOrDefault(m => m.Name == ShadowHelperName);
            var cull = pipeline.Methods.SingleOrDefault(m => m.Name == "CullShadowCasters");
            return marker != null && marker.IsPublic && marker.IsLiteral && Equals(marker.Constant, 1)
                && marker.FieldType.FullName == "System.Int32" && helper?.HasBody == true && cull?.HasBody == true
                && helper.Body.ExceptionHandlers.Count == 1
                && helper.Body.ExceptionHandlers[0].HandlerType == ExceptionHandlerType.Finally
                && helper.Body.Instructions.Count(i => IsNativeBridgeCall(i, "BeginShadowCulling")) == 1
                && helper.Body.Instructions.Count(i => IsNativeBridgeCall(i, "EndShadowCulling")) == 1
                && cull.Body.Instructions.Count(i => i.Operand is MethodReference m
                    && m.DeclaringType.FullName == PipelineType && m.Name == ShadowHelperName) == 1;
        }

        private static bool TryPrepareShadowCulling(TypeDefinition pipeline, TypeDefinition bridge,
            out ShadowCullingPlan plan, out string reason)
        {
            plan = null;
            reason = "CullShadowCasters has an unsupported camera or shadow-caster culling layout.";
            if (pipeline.Fields.Any(f => f.Name == ShadowMarkerName)
                || pipeline.Methods.Any(m => m.Name == ShadowHelperName)) return false;
            var methods = pipeline.Methods.Where(m => m.Name == "CullShadowCasters").ToArray();
            if (methods.Length != 1 || !methods[0].IsStatic || !methods[0].HasBody) return false;
            var method = methods[0];
            var camera = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == CameraType);
            var calls = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m
                && m.DeclaringType.FullName == "UnityEngine.Rendering.ScriptableRenderContext" && m.Name == "CullShadowCasters"
                && m.HasThis && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 2).ToArray();
            if (camera == null || calls.Length != 1) return false;
            var enter = BridgeMethod(bridge, "BeginShadowCulling", "System.Void", "System.Object");
            var exit = BridgeMethod(bridge, "EndShadowCulling", "System.Void");
            if (enter == null || exit == null) return false;
            plan = new ShadowCullingPlan { method = method, enter = enter, exit = exit, cull = (MethodReference)calls[0].Operand,
                call = calls[0], camera = camera };
            return true;
        }

        private static void ApplyShadowCulling(TypeDefinition pipeline, ShadowCullingPlan plan)
        {
            var module = pipeline.Module;
            var helper = new MethodDefinition(ShadowHelperName,
                MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
            helper.Parameters.Add(new ParameterDefinition("context", ParameterAttributes.None, new ByReferenceType(module.ImportReference(plan.cull.DeclaringType))));
            helper.Parameters.Add(new ParameterDefinition("cullingResults", ParameterAttributes.None, module.ImportReference(plan.cull.Parameters[0].ParameterType)));
            helper.Parameters.Add(new ParameterDefinition("cullingInfos", ParameterAttributes.None, module.ImportReference(plan.cull.Parameters[1].ParameterType)));
            helper.Parameters.Add(new ParameterDefinition("camera", ParameterAttributes.None, module.TypeSystem.Object));
            var il = helper.Body.GetILProcessor();
            il.Append(Instruction.Create(OpCodes.Ldarg_3));
            il.Append(Instruction.Create(OpCodes.Call, module.ImportReference(plan.enter)));
            var start = Instruction.Create(OpCodes.Ldarg_0);
            var cleanup = Instruction.Create(OpCodes.Call, module.ImportReference(plan.exit));
            var done = Instruction.Create(OpCodes.Ret);
            il.Append(start);
            il.Append(Instruction.Create(OpCodes.Ldarg_1));
            il.Append(Instruction.Create(OpCodes.Ldarg_2));
            il.Append(Instruction.Create(OpCodes.Call, module.ImportReference(plan.cull)));
            il.Append(Instruction.Create(OpCodes.Leave, done));
            il.Append(cleanup);
            il.Append(Instruction.Create(OpCodes.Endfinally));
            il.Append(done);
            helper.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
            {
                TryStart = start, TryEnd = cleanup, HandlerStart = cleanup, HandlerEnd = done,
            });
            pipeline.Methods.Add(helper);
            plan.method.Body.SimplifyMacros();
            InsertBefore(plan.method, plan.call, new[] { Instruction.Create(OpCodes.Ldarg, plan.camera) });
            plan.call.Operand = helper;
            plan.method.Body.OptimizeMacros();
            helper.Body.OptimizeMacros();
        }

        private sealed class NativeLoop
        {
            public int stage;
            public Instruction raster;
            public Instruction increment;
            public Instruction boundLoad;
            public VariableDefinition iteration;
            public VariableDefinition mask;
            public VariableDefinition native;
            public VariableDefinition active;
        }

        private sealed class RasterSite
        {
            public MethodDefinition method;
            public Instruction insertion;
            public ParameterDefinition graph;
            public ParameterDefinition camera;
            public VariableDefinition builder;
            public MethodDefinition callback;
        }

        private sealed class NativePlan
        {
            public MethodDefinition method;
            public ParameterDefinition graph;
            public ParameterDefinition camera;
            public VariableDefinition output;
            public FieldReference depth;
            public Instruction begin;
            public MethodDefinition beginMethod;
            public MethodDefinition prepareMethod;
            public MethodDefinition completeMethod;
            public MethodDefinition readsMethod;
            public MethodDefinition xrGetter;
            public FieldDefinition xrViews;
            public NativeLoop[] loops;
            public readonly List<RasterSite> rasterSites = new List<RasterSite>();
        }

        private static bool NativeRetestInstalled(TypeDefinition pipeline, FieldDefinition marker)
        {
            if (marker == null || !marker.IsPublic || !marker.IsLiteral
                || marker.FieldType.FullName != "System.Int32" || !Equals(marker.Constant, NativeHookVersion)) return false;
            var prepass = pipeline.Methods.SingleOrDefault(m => m.Name == "RenderPrepass");
            if (prepass == null || !prepass.HasBody) return false;
            foreach (var name in new[] { XRPassHelperName, XRViewsHelperName })
            {
                var helper = pipeline.Methods.SingleOrDefault(m => m.Name == name);
                if (helper == null || !helper.IsPublic || !helper.IsStatic || !helper.HasBody
                    || helper.Parameters.Count != 1 || helper.Parameters[0].ParameterType.FullName != CameraType
                    || helper.Body.Instructions.Count != 3) return false;
                if (name == XRPassHelperName)
                {
                    if (helper.ReturnType.FullName != "UnityEngine.Experimental.Rendering.XRPass"
                        || !(helper.Body.Instructions[1].Operand is MethodReference getter)
                        || getter.DeclaringType.FullName != CameraType || getter.Name != "get_xr") return false;
                }
                else if (helper.ReturnType.FullName != CameraType + "/ViewConstants[]"
                    || !(helper.Body.Instructions[1].Operand is FieldReference views)
                    || views.DeclaringType.FullName != CameraType || views.Name != "m_XRViewConstants") return false;
            }
            foreach (var name in new[] { "TryBeginStage", "PreparePass", "CompletePass" })
                if (prepass.Body.Instructions.Count(i => IsNativeBridgeCall(i, name)) != 2) return false;
            foreach (var pair in new[] { ("RenderRayTracingDepthPrepass", 1), ("RenderDepthPrepass", 2), ("RenderObjectsMotionVectors", 1),
                ("RenderGBuffer", 1), ("RenderForwardOpaque", 1) })
            {
                var method = pipeline.Methods.SingleOrDefault(m => m.Name == pair.Item1);
                if (method == null || !method.HasBody
                    || method.Body.Instructions.Count(i => IsNativeBridgeCall(i, "DeclareRasterReads") || IsNativeBridgeCall(i, "DeclareLegacyRasterReads")) != pair.Item2)
                    return false;
            }
            return true;
        }

        private static bool IsNativeBridgeCall(Instruction instruction, string name) =>
            instruction.OpCode == OpCodes.Call && instruction.Operand is MethodReference method
            && method.DeclaringType.FullName == BridgeType && method.Name == name;

        private static MethodDefinition BridgeMethod(TypeDefinition bridge, string name, string result, params string[] parameters) =>
            bridge.Methods.SingleOrDefault(m => m.Name == name && m.IsPublic && m.IsStatic
                && m.ReturnType.FullName == result && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters));

        private static bool TryPrepareNativeRetest(MethodDefinition method, TypeDefinition bridge,
            ParameterDefinition graph, ParameterDefinition camera, VariableDefinition output, FieldReference depth,
            out NativePlan plan, out string reason)
        {
            plan = new NativePlan { method = method, graph = graph, camera = camera, output = output, depth = depth };
            reason = "The native retest bridge has an unsupported signature.";
            plan.beginMethod = BridgeMethod(bridge, "TryBeginStage", "System.Boolean", GraphType, "System.Object", "System.Int32");
            plan.prepareMethod = BridgeMethod(bridge, "PreparePass", "System.UInt32", GraphType, "System.Object", TextureType,
                "System.Int32", "System.Int32", "System.Boolean", "System.Boolean", "System.UInt32");
            plan.completeMethod = BridgeMethod(bridge, "CompletePass", "System.Void", GraphType, "System.Object", TextureType,
                "System.Int32", "System.Int32", "System.Boolean", "System.Boolean");
            plan.readsMethod = BridgeMethod(bridge, "DeclareRasterReads", "System.Void", GraphType, "System.Object",
                "UnityEngine.Rendering.RenderGraphModule.IBaseRenderGraphBuilder");
            if (plan.beginMethod == null || plan.prepareMethod == null || plan.completeMethod == null || plan.readsMethod == null)
                return false;
            reason = "The HDRP XR camera data layout is unsupported.";
            var hdCamera = camera.ParameterType.Resolve();
            plan.xrGetter = hdCamera.Methods.SingleOrDefault(m => m.Name == "get_xr" && !m.IsStatic
                && m.Parameters.Count == 0 && m.ReturnType.FullName == "UnityEngine.Experimental.Rendering.XRPass");
            plan.xrViews = hdCamera.Fields.SingleOrDefault(f => f.Name == "m_XRViewConstants" && !f.IsStatic
                && f.FieldType.FullName == CameraType + "/ViewConstants[]");
            if (plan.xrGetter == null || plan.xrViews == null
                || method.DeclaringType.Methods.Any(m => m.Name == XRPassHelperName || m.Name == XRViewsHelperName)) return false;
            if (method.DeclaringType.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
                .Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == BridgeType && m.Name != "Invoke"))
            {
                reason = "An incomplete native retest adapter was found.";
                return false;
            }

            reason = "The native HDRP depth/GBuffer retest loops have an unsupported layout.";
            var selector = Calls(method, "GetOccluderPass");
            if (selector.Length != 1) return false;
            var selectorStore = NextCode(selector[0]);
            if (selectorStore?.OpCode != OpCodes.Stloc || !(selectorStore.Operand is VariableDefinition selection)
                || selection.VariableType.Name != "OccluderPass") return false;
            // culling must be prepared before BeforeRendering custom passes can draw BRG instances
            plan.begin = method.Body.Instructions[0];
            if (!TryFindNativeLoop(method, "RenderDepthPrepass", 0, out var depthLoop)
                || !TryFindNativeLoop(method, "RenderGBuffer", 1, out var gbufferLoop)) return false;
            plan.loops = new[] { depthLoop, gbufferLoop };
            if (!ReferenceEquals(depthLoop.native, gbufferLoop.native)) return false;

            reason = "The native HDRP raster builders have an unsupported layout.";
            foreach (var pair in new[] { ("RenderRayTracingDepthPrepass", 1), ("RenderDepthPrepass", 2), ("RenderObjectsMotionVectors", 1),
                ("RenderGBuffer", 1), ("RenderForwardOpaque", 1) })
            {
                var methods = method.DeclaringType.Methods.Where(m => m.Name == pair.Item1).ToArray();
                if (methods.Length != 1 || !methods[0].HasBody) return false;
                var raster = methods[0];
                raster.Body.SimplifyMacros();
                var graphArgs = raster.Parameters.Where(p => p.ParameterType.FullName == GraphType).ToArray();
                var cameraArgs = raster.Parameters.Where(p => p.ParameterType.FullName == CameraType).ToArray();
                if (graphArgs.Length != 1 || cameraArgs.Length != 1) return false;
                var builders = raster.Body.Instructions.Where(i => i.Operand is MethodReference m
                    && m.DeclaringType.FullName == GraphType && (m.Name == "AddUnsafePass" || m.Name == "AddRenderPass")).ToArray();
                if (builders.Length != pair.Item2) return false;
                foreach (var builderCall in builders)
                {
                    var store = NextCode(builderCall);
                    if (store?.OpCode != OpCodes.Stloc || !(store.Operand is VariableDefinition builder)) return false;
                    MethodDefinition callback = plan.readsMethod;
                    if (builder.VariableType.FullName == "UnityEngine.Rendering.RenderGraphModule.RenderGraphBuilder")
                        callback = BridgeMethod(bridge, "DeclareLegacyRasterReads", "System.Void", GraphType, "System.Object", builder.VariableType.FullName);
                    else if (builder.VariableType.FullName != "UnityEngine.Rendering.RenderGraphModule.IUnsafeRenderGraphBuilder") return false;
                    if (store.Next == null || callback == null) return false;
                    plan.rasterSites.Add(new RasterSite
                    {
                        method = raster, insertion = store.Next, graph = graphArgs[0], camera = cameraArgs[0], builder = builder, callback = callback,
                    });
                }
            }
            return true;
        }

        private static bool TryFindNativeLoop(MethodDefinition method, string rasterName, int stage, out NativeLoop loop)
        {
            loop = null;
            var instructions = method.Body.Instructions;
            var rasterCalls = Calls(method, rasterName);
            if (rasterCalls.Length != 1) return false;
            var rasterCall = rasterCalls[0];
            int rasterIndex = instructions.IndexOf(rasterCall);
            var backEdges = instructions.Where(i => i.OpCode.FlowControl == FlowControl.Cond_Branch
                && i.Operand is Instruction target && instructions.IndexOf(target) < rasterIndex
                && instructions.IndexOf(i) > rasterIndex).ToArray();
            if (backEdges.Length != 1) return false;
            var backEdge = backEdges[0];
            var loopStart = SkipNops((Instruction)backEdge.Operand);
            if (loopStart.OpCode != OpCodes.Ldc_I4 || !Equals(loopStart.Operand, -1)) return false;
            var maskStore = NextCode(loopStart);
            if (maskStore?.OpCode != OpCodes.Stloc || !(maskStore.Operand is VariableDefinition mask)
                || mask.VariableType.FullName != "System.UInt32") return false;
            var nativeLoad = NextCode(maskStore);
            if (nativeLoad?.OpCode != OpCodes.Ldloc || !(nativeLoad.Operand is VariableDefinition native)
                || native.VariableType.FullName != "System.Boolean") return false;
            var nativeBranch = NextCode(nativeLoad);
            if (nativeBranch?.OpCode != OpCodes.Brfalse || !(nativeBranch.Operand is Instruction rasterEntry)) return false;
            var raster = SkipNops(rasterEntry);
            int rasterStart = instructions.IndexOf(raster);
            var initialTests = instructions.Skip(instructions.IndexOf(loopStart)).Take(rasterStart - instructions.IndexOf(loopStart))
                .Where(i => i.Operand is MethodReference m && m.DeclaringType.FullName == PipelineType && m.Name == "InstanceOcclusionTest").ToArray();
            var maskCalls = instructions.Skip(instructions.IndexOf(loopStart)).Take(rasterStart - instructions.IndexOf(loopStart))
                .Where(i => i.Operand is MethodReference m && m.DeclaringType.FullName == "UnityEngine.Rendering.OcclusionTestMethods"
                    && m.Name == "GetBatchLayerMask" && m.ReturnType.FullName == "System.UInt32").ToArray();
            if (initialTests.Length != 1 || maskCalls.Length != 1 || NextCode(maskCalls[0])?.OpCode != OpCodes.Stloc
                || !ReferenceEquals(NextCode(maskCalls[0]).Operand, mask)) return false;
            if (rasterStart >= rasterIndex || raster.OpCode != OpCodes.Ldarg || raster.Operand != method.Body.ThisParameter) return false;
            var rasterArgs = new List<Instruction>();
            for (var instruction = raster; instruction != rasterCall; instruction = NextCode(instruction))
            {
                if (instruction == null || instructions.IndexOf(instruction) > rasterIndex) return false;
                if (instruction.OpCode != OpCodes.Ldarg && instruction.OpCode != OpCodes.Ldarga
                    && instruction.OpCode != OpCodes.Ldloc && instruction.OpCode != OpCodes.Ldloca)
                    return false;
                rasterArgs.Add(instruction);
            }
            if (rasterArgs.Count != (stage == 0 ? 6 : 8)
                || !rasterArgs.Any(i => i.OpCode == OpCodes.Ldloc && ReferenceEquals(i.Operand, mask))) return false;

            int end = instructions.IndexOf(backEdge);
            var nativeBoundLoads = instructions.Skip(rasterIndex + 1).Take(end - rasterIndex - 1)
                .Where(i => i.OpCode == OpCodes.Ldloc && ReferenceEquals(i.Operand, native)
                    && NextCode(i)?.OpCode == OpCodes.Brtrue).ToArray();
            if (nativeBoundLoads.Length != 1) return false;
            var boundLoad = nativeBoundLoads[0];
            var boundBranch = NextCode(boundLoad);
            var one = NextCode(boundBranch);
            var skipTwo = NextCode(one);
            if (one?.OpCode != OpCodes.Ldc_I4 || !Equals(one.Operand, 1)
                || skipTwo?.OpCode != OpCodes.Br || !(boundBranch.Operand is Instruction twoTarget)) return false;
            var two = SkipNops(twoTarget);
            if (two?.OpCode != OpCodes.Ldc_I4 || !Equals(two.Operand, 2)
                || !ReferenceEquals(SkipNops((Instruction)skipTwo.Operand), NextCode(two))) return false;
            var indexLoad = PreviousCode(boundLoad);
            if (indexLoad?.OpCode != OpCodes.Ldloc || !(indexLoad.Operand is VariableDefinition iteration)
                || iteration.VariableType.FullName != "System.Int32") return false;
            var incrementStore = PreviousCode(indexLoad);
            var add = PreviousCode(incrementStore);
            var incrementOne = PreviousCode(add);
            var increment = PreviousCode(incrementOne);
            if (incrementStore?.OpCode != OpCodes.Stloc || !ReferenceEquals(incrementStore.Operand, iteration)
                || add?.OpCode != OpCodes.Add || incrementOne?.OpCode != OpCodes.Ldc_I4 || !Equals(incrementOne.Operand, 1)
                || increment?.OpCode != OpCodes.Ldloc || !ReferenceEquals(increment.Operand, iteration)) return false;
            int incrementIndex = instructions.IndexOf(increment);
            var updates = instructions.Skip(rasterIndex + 1).Take(incrementIndex - rasterIndex - 1)
                .Where(i => i.Operand is MethodReference m && m.DeclaringType.FullName == PipelineType && m.Name == "UpdateInstanceOccluders").ToArray();
            if (updates.Length != 1) return false;
            var finalTests = instructions.Skip(instructions.IndexOf(updates[0]) + 1)
                .Take(incrementIndex - instructions.IndexOf(updates[0]) - 1)
                .Where(i => i.Operand is MethodReference m && m.DeclaringType.FullName == PipelineType && m.Name == "InstanceOcclusionTest").ToArray();
            if (finalTests.Length != 1) return false;
            foreach (var instruction in instructions)
            {
                if (!(instruction.Operand is Instruction target)) continue;
                int from = instructions.IndexOf(instruction);
                int to = instructions.IndexOf(target);
                if (to > rasterStart && to <= rasterIndex && (from < rasterStart || from > rasterIndex)) return false;
                if (to > incrementIndex && to < instructions.IndexOf(indexLoad)) return false;
            }
            loop = new NativeLoop { stage = stage, raster = rasterEntry, increment = increment,
                boundLoad = boundLoad, iteration = iteration, mask = mask, native = native };
            return true;
        }

        private static void ApplyNativeRetest(ModuleDefinition module, NativePlan plan)
        {
            var method = plan.method;
            var processor = method.Body.GetILProcessor();
            var begin = new List<Instruction>();
            foreach (var loop in plan.loops)
            {
                loop.active = new VariableDefinition(module.TypeSystem.Boolean);
                method.Body.Variables.Add(loop.active);
                begin.Add(Instruction.Create(OpCodes.Ldarg, plan.graph));
                begin.Add(Instruction.Create(OpCodes.Ldarg, plan.camera));
                begin.Add(Instruction.Create(OpCodes.Ldc_I4, loop.stage));
                begin.Add(Instruction.Create(OpCodes.Call, module.ImportReference(plan.beginMethod)));
                begin.Add(Instruction.Create(OpCodes.Stloc, loop.active));
            }
            InsertBefore(method, plan.begin, begin);
            foreach (var loop in plan.loops)
            {
                var prepare = NativeHookArguments(plan, loop);
                prepare.Add(Instruction.Create(OpCodes.Ldloc, loop.mask));
                prepare.Add(Instruction.Create(OpCodes.Call, module.ImportReference(plan.prepareMethod)));
                prepare.Add(Instruction.Create(OpCodes.Stloc, loop.mask));
                InsertBefore(method, loop.raster, prepare);
                var complete = NativeHookArguments(plan, loop);
                complete.Add(Instruction.Create(OpCodes.Call, module.ImportReference(plan.completeMethod)));
                InsertBefore(method, loop.increment, complete);
                var activeLoad = Instruction.Create(OpCodes.Ldloc, loop.active);
                processor.InsertAfter(loop.boundLoad, activeLoad);
                processor.InsertAfter(activeLoad, Instruction.Create(OpCodes.Or));
            }
            foreach (var site in plan.rasterSites)
            {
                InsertBefore(site.method, site.insertion, new[]
                {
                    Instruction.Create(OpCodes.Ldarg, site.graph),
                    Instruction.Create(OpCodes.Ldarg, site.camera),
                    Instruction.Create(OpCodes.Ldloc, site.builder),
                    Instruction.Create(OpCodes.Call, module.ImportReference(site.callback)),
                });
            }
            foreach (var raster in plan.rasterSites.Select(s => s.method).Distinct()) raster.Body.OptimizeMacros();
        }

        private static List<Instruction> NativeHookArguments(NativePlan plan, NativeLoop loop) => new List<Instruction>
        {
            Instruction.Create(OpCodes.Ldarg, plan.graph),
            Instruction.Create(OpCodes.Ldarg, plan.camera),
            Instruction.Create(OpCodes.Ldloca, plan.output),
            Instruction.Create(OpCodes.Ldfld, plan.depth),
            Instruction.Create(OpCodes.Ldc_I4, loop.stage),
            Instruction.Create(OpCodes.Ldloc, loop.iteration),
            Instruction.Create(OpCodes.Ldloc, loop.native),
            Instruction.Create(OpCodes.Ldloc, loop.active),
        };

        private static void InsertBefore(MethodDefinition method, Instruction insertion, IEnumerable<Instruction> instructions)
        {
            var added = instructions.ToArray();
            foreach (var instruction in method.Body.Instructions)
            {
                if (ReferenceEquals(instruction.Operand, insertion)) instruction.Operand = added[0];
                else if (instruction.Operand is Instruction[] targets)
                    for (int i = 0; i < targets.Length; i++)
                        if (ReferenceEquals(targets[i], insertion)) targets[i] = added[0];
            }
            foreach (var handler in method.Body.ExceptionHandlers)
            {
                if (ReferenceEquals(handler.TryStart, insertion)) handler.TryStart = added[0];
                if (ReferenceEquals(handler.TryEnd, insertion)) handler.TryEnd = added[0];
                if (ReferenceEquals(handler.HandlerStart, insertion)) handler.HandlerStart = added[0];
                if (ReferenceEquals(handler.HandlerEnd, insertion)) handler.HandlerEnd = added[0];
                if (ReferenceEquals(handler.FilterStart, insertion)) handler.FilterStart = added[0];
            }
            var processor = method.Body.GetILProcessor();
            foreach (var instruction in added) processor.InsertBefore(insertion, instruction);
        }
        private static bool TryFindInsertion(MethodDefinition method, out Instruction insertion,
            out ParameterDefinition graph, out ParameterDefinition camera, out VariableDefinition output,
            out FieldReference depthField, out string reason)
        {
            insertion = null;
            graph = null;
            camera = null;
            output = null;
            depthField = null;
            reason = "RenderPrepass depth-loop layout is unsupported.";
            var outputType = method.DeclaringType.NestedTypes.SingleOrDefault(t => t.Name == "PrepassOutput");
            if (outputType == null || !outputType.IsValueType || method.IsStatic
                || method.ReturnType.FullName != outputType.FullName) return false;
            var graphs = method.Parameters.Where(p => p.ParameterType.FullName == GraphType).ToArray();
            var cameras = method.Parameters.Where(p => p.ParameterType.FullName == CameraType).ToArray();
            if (graphs.Length != 1 || cameras.Length != 1) return false;
            graph = graphs[0];
            camera = cameras[0];
            depthField = outputType.Fields.SingleOrDefault(f => f.Name == "depthBuffer" && f.FieldType.FullName == TextureType);
            if (depthField == null) return false;

            var instructions = method.Body.Instructions;
            var depthCalls = Calls(method, "RenderDepthPrepass");
            var gbufferCalls = Calls(method, "RenderGBuffer");
            var skyCalls = Calls(method, "PreRenderSky");
            var resolveCalls = Calls(method, "ResolvePrepassBuffers");
            var cameraMotionCalls = Calls(method, "RenderCameraMotionVectors");
            var objectMotionCalls = Calls(method, "RenderObjectsMotionVectors");
            var occluderCalls = Calls(method, "UpdateInstanceOccluders");
            if (depthCalls.Length != 1 || gbufferCalls.Length != 1 || skyCalls.Length != 1
                || resolveCalls.Length != 1 || cameraMotionCalls.Length != 2
                || objectMotionCalls.Length != 2 || occluderCalls.Length != 2)
            {
                reason = "Expected one depth loop and one GBuffer loop with their motion-vector and occluder passes.";
                return false;
            }
            var depthCall = depthCalls[0];
            var depthMethod = (MethodReference)depthCall.Operand;
            if (depthMethod.ReturnType.FullName != "System.Boolean" || depthMethod.Parameters.Count != 5
                || depthMethod.Parameters[0].ParameterType.FullName != GraphType
                || depthMethod.Parameters[3].ParameterType.FullName != CameraType
                || depthMethod.Parameters[4].ParameterType.FullName != outputType.FullName + "&")
                return false;
            var outputLoad = PreviousCode(depthCall);
            if (outputLoad?.OpCode != OpCodes.Ldloca || !(outputLoad.Operand is VariableDefinition outputLocal)
                || outputLocal.VariableType.FullName != outputType.FullName) return false;
            output = outputLocal;

            int depthIndex = instructions.IndexOf(depthCall);
            int firstCameraMotion = instructions.IndexOf(cameraMotionCalls[0]);
            var backEdges = instructions.Where(i => i.OpCode.FlowControl == FlowControl.Cond_Branch
                && i.Operand is Instruction target
                && instructions.IndexOf(target) < depthIndex
                && instructions.IndexOf(i) > depthIndex
                && instructions.IndexOf(i) < firstCameraMotion).ToArray();
            if (backEdges.Length != 1)
            {
                reason = "The depth-prepass loop exit is missing or ambiguous.";
                return false;
            }
            var backEdge = backEdges[0];
            int loopStart = instructions.IndexOf((Instruction)backEdge.Operand);
            int loopEnd = instructions.IndexOf(backEdge);
            int objectMotion = instructions.IndexOf(objectMotionCalls[0]);
            int occluder = instructions.IndexOf(occluderCalls[0]);
            int sky = instructions.IndexOf(skyCalls[0]);
            int resolve = instructions.IndexOf(resolveCalls[0]);
            int gbuffer = instructions.IndexOf(gbufferCalls[0]);
            if (!(depthIndex < objectMotion && objectMotion < occluder && occluder < loopEnd
                && loopEnd < firstCameraMotion && firstCameraMotion < sky && sky < resolve && resolve < gbuffer
                && gbuffer < instructions.IndexOf(occluderCalls[1])
                && gbuffer < instructions.IndexOf(objectMotionCalls[1])
                && gbuffer < instructions.IndexOf(cameraMotionCalls[1]))) return false;

            insertion = backEdge.Next;
            if (insertion == null) return false;
            for (int i = loopStart; i <= loopEnd; i++)
            {
                var current = instructions[i];
                if (current.OpCode.FlowControl == FlowControl.Return || current.OpCode.FlowControl == FlowControl.Throw)
                    return false;
                if (current.Operand is Instruction target)
                {
                    int index = instructions.IndexOf(target);
                    if (index < loopStart || index > loopEnd) return false;
                }
                else if (current.Operand is Instruction[]) return false;
            }
            foreach (var handler in method.Body.ExceptionHandlers)
                if (ReferenceEquals(handler.TryStart, insertion) || ReferenceEquals(handler.TryEnd, insertion)
                    || ReferenceEquals(handler.HandlerStart, insertion) || ReferenceEquals(handler.HandlerEnd, insertion)
                    || ReferenceEquals(handler.FilterStart, insertion)) return false;

            var msaaCalls = instructions.Where(i => i.Operand is MethodReference m
                && m.DeclaringType.FullName == CameraType && m.Name == "get_msaaEnabled").ToArray();
            if (msaaCalls.Length != 1) return false;
            var msaaStore = NextCode(msaaCalls[0]);
            if (msaaStore?.OpCode != OpCodes.Stloc || !(msaaStore.Operand is VariableDefinition msaa)) return false;
            var cursor = SkipNops(insertion);
            if (cursor?.OpCode != OpCodes.Ldloc || !ReferenceEquals(cursor.Operand, msaa)) return false;
            cursor = NextCode(cursor);
            while (cursor?.OpCode == OpCodes.Stloc)
            {
                var copy = cursor.Operand;
                cursor = NextCode(cursor);
                if (cursor?.OpCode != OpCodes.Ldloc || !ReferenceEquals(cursor.Operand, copy)) return false;
                cursor = NextCode(cursor);
            }
            if (cursor?.OpCode != OpCodes.Brfalse || !(cursor.Operand is Instruction motionEnd)
                || instructions.IndexOf(cursor) >= firstCameraMotion
                || instructions.IndexOf(motionEnd) <= firstCameraMotion || instructions.IndexOf(motionEnd) >= sky)
            {
                reason = "The depth-loop exit no longer precedes MSAA camera motion vectors.";
                return false;
            }
            // reject alternate entries that would bypass the inserted callback.
            int insertionIndex = instructions.IndexOf(insertion);
            int motionEndIndex = instructions.IndexOf(motionEnd);
            foreach (var current in instructions)
            {
                if (!(current.Operand is Instruction target)) continue;
                int from = instructions.IndexOf(current);
                int to = instructions.IndexOf(target);
                if (to > insertionIndex && to < motionEndIndex && (from < insertionIndex || from >= motionEndIndex))
                    return false;
            }
            return true;
        }

        private static Instruction[] Calls(MethodDefinition method, string name) =>
            method.Body.Instructions.Where(i => i.Operand is MethodReference m
                && m.DeclaringType.FullName == PipelineType && m.Name == name
                && (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)).ToArray();

        private static bool IsBridgeCall(Instruction instruction) =>
            instruction.Operand is MethodReference method && method.DeclaringType.FullName == BridgeType
            && method.Name == "Invoke" && instruction.OpCode == OpCodes.Call;

        private static Instruction SkipNops(Instruction instruction)
        {
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction.Next;
            return instruction;
        }

        private static Instruction NextCode(Instruction instruction) => SkipNops(instruction.Next);

        private static Instruction PreviousCode(Instruction instruction)
        {
            instruction = instruction?.Previous;
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction?.Previous;
            return instruction;
        }

        private static ILPostProcessResult Unchanged(string reason) =>
            CodeGenHelpers.Warning("BRGIR HDRP retest hook was not installed: " + reason + " Original HDRP assembly retained.");
    }
}
