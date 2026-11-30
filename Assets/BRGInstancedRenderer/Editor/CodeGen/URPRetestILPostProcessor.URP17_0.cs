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
    public sealed partial class URPRetestILPostProcessor
    {
        static ILPostProcessResult ProcessURP17_0(AssemblyDefinition assembly, TypeDefinition renderer, MethodDefinition main,
            ParameterDefinition graph, MethodReference frame, Instruction nativeSelector, CodeGenHelpers.ReferenceResolver resolver)
        {
            var module = assembly.MainModule;
            var nativeStore = Next(nativeSelector);
            if (nativeStore?.OpCode != OpCodes.Stloc || !(nativeStore.Operand is VariableDefinition native)
                || native.VariableType.MetadataType != MetadataType.Boolean)
                return Unchanged("The older native occluder state is unsupported.");
            var updates = Calls(main, RendererType, "UpdateInstanceOccluders");
            if (updates.Length != 2 || Calls(main, RendererType, "InstanceOcclusionTest").Length != 4
                || !TryFindLoop(main, updates[0], 0, out var depthLoop, native)
                || !TryFindLoop(main, updates[1], 2, out var forwardLoop, native))
                return Unchanged("The two older native loops are unsupported.");
            var schedules = Calls(main, RendererType, "CalculateTextureCopySchedules");
            if (schedules.Length != 1) return Unchanged("The older prepass policy is unsupported.");
            var fullLoad = Previous(schedules[0]);
            var prepassLoad = Previous(fullLoad);
            var deferredLoad = Previous(prepassLoad);
            if (new[] { fullLoad, prepassLoad, deferredLoad }.Any(i => i?.OpCode != OpCodes.Ldloc
                || !(i.Operand is VariableDefinition v) || v.VariableType.MetadataType != MetadataType.Boolean))
                return Unchanged("The older prepass policy values are unsupported.");

            var readers = new List<Reader>();
            foreach (string name in new[] { "DepthOnlyPass", "DepthNormalOnlyPass", "GBufferPass",
                "DrawObjectsPass", "DrawObjectsWithRenderingLayersPass", "MotionVectorRenderPass" })
            {
                if (!TryFindReader(module, name, out var reader)) return Unchanged("Native buffer consumer " + name + " is unsupported.");
                readers.Add(reader);
            }
            var gbuffer = readers.Single(r => r.Method.DeclaringType.Name == "GBufferPass").Method;
            if (gbuffer.Parameters.Count != 5 || gbuffer.Parameters[2].ParameterType.FullName != TextureType
                || gbuffer.Parameters[3].ParameterType.FullName != TextureType || gbuffer.Parameters[4].ParameterType.MetadataType != MetadataType.Boolean)
                return Unchanged("The older GBuffer signature is unsupported.");
            var gbufferCalls = module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions.Where(i => i.Operand is MethodReference r && r.FullName == gbuffer.FullName)
                    .Select(i => new { Method = m, Instruction = i })).ToArray();
            if (gbufferCalls.Length != 1 || gbufferCalls[0].Method != main)
                return Unchanged("The older GBuffer call sites are unsupported.");
            var gbufferCall = gbufferCalls[0].Instruction;
            var args = new List<Instruction>();
            for (var i = Previous(gbufferCall); i != null && args.Count < 10; i = Previous(i)) args.Insert(0, i);
            if (args.Count != 10 || args[0].OpCode != OpCodes.Ldarg || args[0].Operand != main.Body.ThisParameter
                || args[1].OpCode != OpCodes.Ldfld || !(args[1].Operand is FieldReference passField) || passField.FieldType.FullName != gbuffer.DeclaringType.FullName
                || args[2].OpCode != OpCodes.Ldarg || args[2].Operand != graph
                || args[3].OpCode != OpCodes.Ldarg || args[3].Operand != main.Body.ThisParameter
                || !(args[4].Operand is MethodReference fg) || fg.FullName != frame.FullName
                || args[5].OpCode != OpCodes.Ldloc || !(args[6].Operand is MethodReference color) || color.Name != "get_activeColorTexture"
                || args[7].OpCode != OpCodes.Ldloc || !(args[8].Operand is MethodReference depth) || depth.Name != "get_activeDepthTexture"
                || args[9].OpCode != OpCodes.Ldloc)
                return Unchanged("The older GBuffer arguments are unsupported.");
            var init = gbuffer.DeclaringType.Methods.SingleOrDefault(m => m.Name == "InitRendererLists" && m.HasBody);
            if (init == null || init.Parameters.Last().ParameterType.MetadataType != MetadataType.Boolean)
                return Unchanged("The older GBuffer renderer-list method is unsupported.");
            init.Body.SimplifyMacros();
            var filteringLoads = init.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldfld
                && i.Operand is FieldReference f && f.Name == "m_FilteringSettings").ToArray();
            if (filteringLoads.Length != 1 || Next(filteringLoads[0])?.OpCode != OpCodes.Stloc)
                return Unchanged("The older GBuffer filter copy is unsupported.");
            var filterStore = Next(filteringLoads[0]);
            var filter = (VariableDefinition)filterStore.Operand;
            var setter = module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
                .Select(i => i.Operand).OfType<MethodReference>().FirstOrDefault(m => m.Name == "set_batchLayerMask"
                    && m.DeclaringType.FullName == "UnityEngine.Rendering.FilteringSettings");
            var initCalls = gbuffer.DeclaringType.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions
                .Where(i => i.Operand is MethodReference r && r.FullName == init.FullName).Select(i => new { Method = m, Instruction = i })).ToArray();
            foreach (var site in initCalls) site.Method.Body.SimplifyMacros();
            if (setter == null || initCalls.Length != 2 || initCalls.Count(c => c.Method == gbuffer) != 1
                || initCalls.Any(c => Previous(c.Instruction)?.OpCode != OpCodes.Ldc_I4
                    || (int)Previous(c.Instruction).Operand != (c.Method == gbuffer ? 1 : 0)))
                return Unchanged("The older GBuffer filter calls are unsupported.");
            if (!TryFindURP17_0GBufferReuse(gbuffer, out var reusePlan))
                return Unchanged("The older GBuffer attachment reuse is unsupported.");

            var bridgeRef = module.AssemblyReferences.SingleOrDefault(r => r.Name == BridgeAssembly);
            var bridge = bridgeRef == null ? null : resolver.Resolve(bridgeRef).MainModule.GetType(BridgeType);
            if (bridge == null || !bridge.IsPublic) return Unchanged("The URP retest bridge is unavailable.");
            var begin = ImportBridge(module, bridge, "TryBeginStage", "System.Boolean", GraphType, "System.Object", "System.Int32");
            var phase = ImportBridge(module, bridge, "InvokePhase", "System.Void", GraphType, "System.Object", TextureType, "System.Int32", "System.Int32", "System.Boolean");
            var mask = ImportBridge(module, bridge, "GetBatchLayerMask", "System.UInt32", "System.UInt32", "System.Boolean", "System.Boolean", "System.Int32");
            var read = ImportBridge(module, bridge, "DeclareReadResources", "System.Void", GraphType, "System.Object", "UnityEngine.Rendering.RenderGraphModule.IBaseRenderGraphBuilder");
            if (begin == null || phase == null || mask == null || read == null) return Unchanged("The URP retest bridge signature is incompatible.");
            var engine = resolver.Resolve(module.AssemblyReferences.Single(r => r.Name == "UnityEngine.CoreModule")).MainModule;
            var preserve = engine.GetType("UnityEngine.Scripting.PreserveAttribute")?.Methods.SingleOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0);
            if (preserve == null) return Unchanged("PreserveAttribute is unavailable.");

            var active = Enumerable.Range(0, 3).Select(_ => new VariableDefinition(module.TypeSystem.Boolean)).ToArray();
            foreach (var value in active) main.Body.Variables.Add(value);
            InstallURP17_0Begin(main, Next(nativeStore), graph, frame, (VariableDefinition)fullLoad.Operand,
                (VariableDefinition)prepassLoad.Operand, (VariableDefinition)deferredLoad.Operand, begin, active);
            var gbufferLoop = AddURP17_0GBufferLoop(main, args[0], Next(gbufferCall), args[7], depth);
            var gbufferMask = new ParameterDefinition("batchLayerMask", ParameterAttributes.None, module.TypeSystem.UInt32);
            var originalRender = new MethodDefinition(gbuffer.Name, gbuffer.Attributes, gbuffer.ReturnType);
            foreach (var parameter in gbuffer.Parameters)
                originalRender.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, parameter.ParameterType));
            originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
            foreach (var parameter in originalRender.Parameters) originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg, parameter));
            originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_M1));
            originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
            originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Call, gbuffer));
            originalRender.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
            gbuffer.DeclaringType.Methods.Add(originalRender);
            gbuffer.Parameters.Add(gbufferMask);
            var reuse = new ParameterDefinition("reuseGBuffer", ParameterAttributes.None, module.TypeSystem.Boolean);
            gbuffer.Parameters.Add(reuse);
            gbufferCall.Operand = gbuffer;
            var mainIL = main.Body.GetILProcessor();
            mainIL.InsertBefore(gbufferCall, Instruction.Create(OpCodes.Ldloc, gbufferLoop.Mask));
            mainIL.InsertBefore(gbufferCall, Instruction.Create(OpCodes.Ldloc, gbufferLoop.Iteration));
            mainIL.InsertBefore(gbufferCall, Instruction.Create(OpCodes.Ldc_I4_0));
            mainIL.InsertBefore(gbufferCall, Instruction.Create(OpCodes.Cgt_Un));
            ApplyURP17_0GBufferReuse(gbuffer, reuse, reusePlan);
            var initMask = new ParameterDefinition("batchLayerMask", ParameterAttributes.None, module.TypeSystem.UInt32);
            init.Parameters.Add(initMask);
            foreach (var site in initCalls)
            {
                site.Instruction.Operand = init;
                site.Method.Body.GetILProcessor().InsertBefore(site.Instruction, site.Method == gbuffer
                    ? Instruction.Create(OpCodes.Ldarg, gbufferMask) : Instruction.Create(OpCodes.Ldc_I4_M1));
            }
            InsertBefore(init, Next(filterStore), new[] { Instruction.Create(OpCodes.Ldloca, filter),
                Instruction.Create(OpCodes.Ldarg, initMask), Instruction.Create(OpCodes.Call, setter) });
            foreach (var loop in new[] { depthLoop, gbufferLoop, forwardLoop })
                InstallLoop(main, loop, graph, frame, active[loop.Stage], phase, mask);
            foreach (var reader in readers)
                InsertBefore(reader.Method, reader.Insertion, new[] { Instruction.Create(OpCodes.Ldarg, reader.Graph),
                    Instruction.Create(OpCodes.Ldarg, reader.Frame), Instruction.Create(OpCodes.Ldloc, reader.Builder), Instruction.Create(OpCodes.Call, read) });
            foreach (var method in readers.Select(r => r.Method).Concat(new[] { main, init, originalRender, reusePlan.Execute })) method.Body.OptimizeMacros();
            InstallAdditionalAdapters(module, renderer, bridge, preserve);
            CodeGenHelpers.AddMarker(renderer, MarkerName, 2, preserve);
            return CodeGenHelpers.Write(assembly, new List<DiagnosticMessage>());
        }

        static void InstallURP17_0Begin(MethodDefinition main, Instruction insertion, ParameterDefinition graph, MethodReference frame,
            VariableDefinition full, VariableDefinition prepass, VariableDefinition deferred, MethodReference begin, VariableDefinition[] active)
        {
            var opaque = Instruction.Create(OpCodes.Nop);
            var depth = Instruction.Create(OpCodes.Nop);
            var forward = Instruction.Create(OpCodes.Nop);
            var done = Instruction.Create(OpCodes.Nop);
            var code = new List<Instruction>();
            foreach (var value in active) { code.Add(Instruction.Create(OpCodes.Ldc_I4_0)); code.Add(Instruction.Create(OpCodes.Stloc, value)); }
            code.Add(Instruction.Create(OpCodes.Ldloc, prepass)); code.Add(Instruction.Create(OpCodes.Brfalse, opaque));
            code.Add(Instruction.Create(OpCodes.Ldloc, deferred)); code.Add(Instruction.Create(OpCodes.Brfalse, depth));
            code.Add(Instruction.Create(OpCodes.Ldloc, full)); code.Add(Instruction.Create(OpCodes.Brfalse, opaque));
            for (int stage = 0; stage != 3; ++stage)
            {
                if (stage == 0) code.Add(depth);
                else if (stage == 1)
                {
                    code.Add(opaque); code.Add(Instruction.Create(OpCodes.Ldloc, deferred)); code.Add(Instruction.Create(OpCodes.Brfalse, forward));
                }
                else code.Add(forward);
                code.Add(Instruction.Create(OpCodes.Ldarg, graph)); code.Add(Instruction.Create(OpCodes.Ldarg_0));
                code.Add(Instruction.Create(OpCodes.Call, frame)); code.Add(Instruction.Create(OpCodes.Ldc_I4, stage));
                code.Add(Instruction.Create(OpCodes.Call, begin)); code.Add(Instruction.Create(OpCodes.Stloc, active[stage]));
                if (stage != 2) code.Add(Instruction.Create(OpCodes.Br, done));
            }
            code.Add(done); InsertBefore(main, insertion, code);
        }

        static Loop AddURP17_0GBufferLoop(MethodDefinition main, Instruction before, Instruction after, Instruction resource,
            MethodReference depth)
        {
            var types = main.Module.TypeSystem;
            var native = new VariableDefinition(types.Boolean);
            var count = new VariableDefinition(types.Int32);
            var iteration = new VariableDefinition(types.Int32);
            var mask = new VariableDefinition(types.UInt32);
            foreach (var value in new[] { native, count, iteration, mask }) main.Body.Variables.Add(value);
            var two = Instruction.Create(OpCodes.Ldc_I4_2);
            var storeCount = Instruction.Create(OpCodes.Stloc, count);
            var countLoad = Instruction.Create(OpCodes.Ldloc, native);
            var start = Instruction.Create(OpCodes.Ldc_I4_M1);
            var maskStore = Instruction.Create(OpCodes.Stloc, mask);
            InsertBefore(main, before, new[] { Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Stloc, native), countLoad,
                Instruction.Create(OpCodes.Brtrue, two), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Br, storeCount), two,
                storeCount, Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Stloc, iteration), start, maskStore });
            var increment = Instruction.Create(OpCodes.Ldloc, iteration);
            InsertBefore(main, after, new[] { increment, Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Add),
                Instruction.Create(OpCodes.Stloc, iteration), Instruction.Create(OpCodes.Ldloc, iteration), Instruction.Create(OpCodes.Ldloc, count),
                Instruction.Create(OpCodes.Blt, start) });
            return new Loop { Stage = 1, Native = native, Iteration = iteration, Mask = mask,
                CountLoad = countLoad, BeforeRaster = before, Increment = increment,
                Depth = new[] { Instruction.Create(OpCodes.Ldloc, (VariableDefinition)resource.Operand), Instruction.Create(OpCodes.Callvirt, depth) } };
        }

        sealed class GBufferReusePlan
        {
            internal TypeDefinition PassData;
            internal VariableDefinition PassDataLocal;
            internal Instruction CreateStart, CreateJoin, DeferredStore, ClearBranch;
            internal MethodDefinition Execute;
            internal ParameterDefinition ExecuteData;
        }

        // 17.0 Render creates a new cleared gbuffer per call
        static bool TryFindURP17_0GBufferReuse(MethodDefinition render, out GBufferReusePlan plan)
        {
            plan = null;
            var code = render.Body.Instructions;
            var passData = render.DeclaringType.NestedTypes.SingleOrDefault(t => t.Name == "PassData");
            if (passData == null) return false;
            var locals = render.Body.Variables.Where(v => v.VariableType.FullName == passData.FullName).ToArray();
            var creates = code.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m
                && m.Name == "CreateRenderGraphTexture" && m.DeclaringType.FullName == RendererType).ToArray();
            if (locals.Length != 1 || creates.Length != 1) return false;
            var store = Next(creates[0]);
            var exit = Next(store);
            var format = code.Take(code.IndexOf(creates[0])).LastOrDefault(i => i.Operand is MethodReference m && m.Name == "set_graphicsFormat");
            var start = Next(format);
            if (store?.OpCode != OpCodes.Stelem_Any || !(store.Operand is TypeReference element) || element.FullName != TextureType
                || exit?.OpCode != OpCodes.Br || !(exit.Operand is Instruction join)
                || start?.OpCode != OpCodes.Ldloc || !(start.Operand is VariableDefinition slices) || slices.VariableType.FullName != TextureType + "[]")
                return false;
            int first = code.IndexOf(start), last = code.IndexOf(store);
            if (code.Any(i => i.Operand is Instruction target && code.IndexOf(target) > first && code.IndexOf(target) <= last)) return false;
            var deferredStores = code.Where(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f
                && f.Name == "deferredLights" && f.DeclaringType.FullName == passData.FullName).ToArray();
            var execute = render.DeclaringType.Methods.SingleOrDefault(m => m.Name == "ExecutePass" && m.IsStatic && m.HasBody);
            var data = execute?.Parameters.SingleOrDefault(p => p.ParameterType.FullName == passData.FullName);
            if (deferredStores.Length != 1 || Next(deferredStores[0]) == null || data == null) return false;
            execute.Body.SimplifyMacros();
            var body = execute.Body.Instructions;
            var overlay = body.Where(i => i.Operand is MethodReference m && m.Name == "get_IsOverlay").ToArray();
            var branch = overlay.Length == 1 ? Next(overlay[0]) : null;
            var clears = body.Where(i => i.Operand is MethodReference m && m.Name == "ClearStencilPartial").ToArray();
            if (branch?.OpCode != OpCodes.Brfalse || !(branch.Operand is Instruction skip) || clears.Length != 1
                || body.IndexOf(clears[0]) < body.IndexOf(branch) || body.IndexOf(clears[0]) > body.IndexOf(skip))
                return false;
            plan = new GBufferReusePlan { PassData = passData, PassDataLocal = locals[0], CreateStart = start, CreateJoin = join,
                DeferredStore = deferredStores[0], ClearBranch = branch, Execute = execute, ExecuteData = data };
            return true;
        }

        static void ApplyURP17_0GBufferReuse(MethodDefinition render, ParameterDefinition reuse, GBufferReusePlan plan)
        {
            var field = new FieldDefinition("BRGIRReuseGBuffer", FieldAttributes.Assembly, render.Module.TypeSystem.Boolean);
            plan.PassData.Fields.Add(field);
            InsertBefore(render, plan.CreateStart, new[] { Instruction.Create(OpCodes.Ldarg, reuse), Instruction.Create(OpCodes.Brtrue, plan.CreateJoin) });
            InsertBefore(render, Next(plan.DeferredStore), new[] { Instruction.Create(OpCodes.Ldloc, plan.PassDataLocal),
                Instruction.Create(OpCodes.Ldarg, reuse), Instruction.Create(OpCodes.Stfld, field) });
            InsertBefore(plan.Execute, Next(plan.ClearBranch), new[] { Instruction.Create(OpCodes.Ldarg, plan.ExecuteData),
                Instruction.Create(OpCodes.Ldfld, field), Instruction.Create(OpCodes.Brtrue, (Instruction)plan.ClearBranch.Operand) });
        }
    }
}