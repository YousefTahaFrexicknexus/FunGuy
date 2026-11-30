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
    public sealed partial class URPRetestILPostProcessor : ILPostProcessor
    {
        const string TargetAssembly = "Unity.RenderPipelines.Universal.Runtime";
        const string RendererType = "UnityEngine.Rendering.Universal.UniversalRenderer";
        const string BridgeAssembly = "Unity.RenderPipelines.GPUDriven.Runtime";
        const string BridgeType = "BRGInstancedRenderer.BRGURPRetestBridge";
        const string GraphType = "UnityEngine.Rendering.RenderGraphModule.RenderGraph";
        const string FrameType = "UnityEngine.Rendering.ContextContainer";
        const string TextureType = "UnityEngine.Rendering.RenderGraphModule.TextureHandle";
        const string MarkerName = "BRGIRRetestHookVersion";

        public override ILPostProcessor GetInstance() => new URPRetestILPostProcessor();
        public override bool WillProcess(ICompiledAssembly input)
            => input.Name == TargetAssembly && !input.Defines.Contains("UNITY_SERVER");

        public override ILPostProcessResult Process(ICompiledAssembly input)
        {
            if (!WillProcess(input)) return null;
            try
            {
                using (var resolver = new CodeGenHelpers.ReferenceResolver(input.References))
                using (var assembly = CodeGenHelpers.Read(input, resolver))
                {
                    var module = assembly.MainModule;
                    var renderer = module.GetType(RendererType);
                    if (renderer == null) return Unchanged("UniversalRenderer was not found.");
                    var marker = renderer.Fields.FirstOrDefault(f => f.Name == MarkerName);
                    var bridgeCalls = module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody)
                        .SelectMany(m => m.Body.Instructions).Where(IsBridgeCall).ToArray();
                    if (marker != null && marker.IsLiteral && Equals(marker.Constant, 2)
                        && bridgeCalls.Count(i => ((MethodReference)i.Operand).Name == "InvokePhase") == 6
                        && bridgeCalls.Any(i => ((MethodReference)i.Operand).Name.StartsWith("ConfigureDepth"))) return null;
                    if (marker != null || bridgeCalls.Length != 0)
                        return Unchanged("An incomplete or conflicting retest adapter was found.");

                    var methods = renderer.Methods.Where(m => m.Name == "OnMainRendering" && m.HasBody).ToArray();
                    if (methods.Length != 1) return Unchanged("OnMainRendering is missing or ambiguous.");
                    var main = methods[0];
                    main.Body.SimplifyMacros();
                    var graph = main.Parameters.SingleOrDefault(p => p.ParameterType.FullName == GraphType);
                    var frameGetter = main.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
                        .FirstOrDefault(m => m.Name == "get_frameData" && m.ReturnType.FullName == FrameType);
                    var nativeSelector = main.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldfld
                        && i.Operand is FieldReference f && f.Name == "useGPUOcclusionCulling").ToArray();
                    if (graph == null || frameGetter == null || nativeSelector.Length != 1)
                        return Unchanged("The native occluder selector is unavailable.");
                    if (!renderer.NestedTypes.Any(t => t.Name == "OccluderPass"))
                        return ProcessURP17_0(assembly, renderer, main, graph, frameGetter, nativeSelector[0], resolver);
                    var selectorBranch = Next(nativeSelector[0]);
                    var selectorLoad = Next(selectorBranch);
                    if (selectorBranch?.OpCode != OpCodes.Brfalse || selectorLoad?.OpCode != OpCodes.Ldloc
                        || !(selectorLoad.Operand is VariableDefinition depthPolicy)
                        || depthPolicy.VariableType.MetadataType != MetadataType.Boolean)
                        return Unchanged("The native occluder selector is unsupported.");

                    var updates = Calls(main, RendererType, "UpdateInstanceOccluders");
                    if (updates.Length != 3 || Calls(main, RendererType, "InstanceOcclusionTest").Length != 6)
                        return Unchanged("The three native occlusion loops were not found.");
                    var loops = new List<Loop>();
                    for (int stage = 0; stage != 3; ++stage)
                    {
                        if (!TryFindLoop(main, updates[stage], stage, out var loop))
                            return Unchanged("Native stage " + stage + " has an unsupported loop layout.");
                        loops.Add(loop);
                    }
                    var readers = new List<Reader>();
                    foreach (string name in new[] { "DepthOnlyPass", "DepthNormalOnlyPass", "GBufferPass",
                        "DrawObjectsPass", "DrawObjectsWithRenderingLayersPass", "MotionVectorRenderPass" })
                    {
                        if (!TryFindReader(module, name, out var reader))
                            return Unchanged("Native buffer consumer " + name + " is unsupported.");
                        readers.Add(reader);
                    }
                    var gbuffer = readers.Single(r => r.Method.DeclaringType.Name == "GBufferPass").Method;
                    var initCalls = Calls(gbuffer, gbuffer.DeclaringType.FullName, "InitRendererLists");
                    var maskParameter = gbuffer.Parameters.LastOrDefault(p => p.ParameterType.MetadataType == MetadataType.UInt32);
                    if (initCalls.Length != 1 || maskParameter == null
                        || !(((MethodReference)initCalls[0].Operand).Parameters.Last().ParameterType.MetadataType == MetadataType.UInt32))
                        return Unchanged("GBuffer batch filtering is unsupported.");
                    var maskArgument = Previous(initCalls[0]);
                    bool fixGBufferMask = maskArgument.OpCode == OpCodes.Ldc_I4 && (int)maskArgument.Operand == -1;
                    if (!fixGBufferMask && !(maskArgument.OpCode == OpCodes.Ldarg && maskArgument.Operand == maskParameter))
                        return Unchanged("GBuffer batch filtering has an unexpected source.");

                    var reference = module.AssemblyReferences.FirstOrDefault(r => r.Name == BridgeAssembly);
                    var bridge = reference == null ? null : resolver.Resolve(reference).MainModule.GetType(BridgeType);
                    if (bridge == null || !bridge.IsPublic) return Unchanged("The URP retest bridge is unavailable.");
                    var begin = ImportBridge(module, bridge, "TryBeginStage", "System.Boolean", GraphType, "System.Object", "System.Int32");
                    var phase = ImportBridge(module, bridge, "InvokePhase", "System.Void", GraphType, "System.Object", TextureType,
                        "System.Int32", "System.Int32", "System.Boolean");
                    var mask = ImportBridge(module, bridge, "GetBatchLayerMask", "System.UInt32", "System.UInt32", "System.Boolean", "System.Boolean", "System.Int32");
                    var read = ImportBridge(module, bridge, "DeclareReadResources", "System.Void", GraphType, "System.Object",
                        "UnityEngine.Rendering.RenderGraphModule.IBaseRenderGraphBuilder");
                    if (begin == null || phase == null || mask == null || read == null)
                        return Unchanged("The URP retest bridge signature is incompatible.");
                    var engineRef = module.AssemblyReferences.Single(r => r.Name == "UnityEngine.CoreModule");
                    var engine = resolver.Resolve(engineRef).MainModule;
                    var preserveType = engine.GetType("UnityEngine.Scripting.PreserveAttribute")
                        ?? engine.ExportedTypes.FirstOrDefault(t => t.FullName == "UnityEngine.Scripting.PreserveAttribute")?.Resolve();
                    var preserve = preserveType?.Methods.SingleOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0);
                    if (preserve == null) return Unchanged("PreserveAttribute is unavailable.");

                    var deferredGetter = main.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>()
                        .FirstOrDefault(m => m.Name == "get_usesDeferredLighting" && m.ReturnType.MetadataType == MetadataType.Boolean);
                    if (deferredGetter == null || !(selectorBranch.Operand is Instruction stageInsertion))
                        return Unchanged("The deferred stage selector is unavailable.");
                    var activeStages = Enumerable.Range(0, 3).Select(_ => new VariableDefinition(module.TypeSystem.Boolean)).ToArray();
                    foreach (var active in activeStages) main.Body.Variables.Add(active);
                    var renderStages = main.Parameters.SingleOrDefault(p => p.Name == "renderStages");
                    var drawOpaque = main.Body.Instructions.Select(i => i.Operand).OfType<FieldReference>()
                        .FirstOrDefault(f => f.Name == "drawOpaquePass" && f.FieldType.MetadataType == MetadataType.Boolean);
                    if ((renderStages == null) != (drawOpaque == null)
                        || renderStages != null && renderStages.ParameterType.GetElementType().FullName != drawOpaque.DeclaringType.FullName)
                        return Unchanged("The opaque stage gate is unsupported.");
                    InstallBegin(main, stageInsertion, graph, frameGetter, depthPolicy, deferredGetter, begin, activeStages, renderStages, drawOpaque);
                    foreach (var loop in loops) InstallLoop(main, loop, graph, frameGetter, activeStages[loop.Stage], phase, mask);
                    foreach (var reader in readers)
                    {
                        InsertBefore(reader.Method, reader.Insertion, new[]
                        {
                            Instruction.Create(OpCodes.Ldarg, reader.Graph), Instruction.Create(OpCodes.Ldarg, reader.Frame),
                            Instruction.Create(OpCodes.Ldloc, reader.Builder), Instruction.Create(OpCodes.Call, read),
                        });
                        reader.Method.Body.OptimizeMacros();
                    }
                    if (fixGBufferMask) { maskArgument.OpCode = OpCodes.Ldarg; maskArgument.Operand = maskParameter; }
                    gbuffer.Body.OptimizeMacros();
                    main.Body.OptimizeMacros();
                    InstallAdditionalAdapters(module, renderer, bridge, preserve);
                    CodeGenHelpers.AddMarker(renderer, MarkerName, 2, preserve);
                    return CodeGenHelpers.Write(assembly, new List<DiagnosticMessage>());
                }
            }
            catch (Exception error) { return Unchanged(error.GetType().Name + ": " + error.Message); }
        }

        sealed class Loop
        {
            internal int Stage;
            internal VariableDefinition Native, Iteration, Mask;
            internal Instruction CountLoad, BeforeRaster, Increment;
            internal Instruction[] Depth;
        }

        static bool TryFindLoop(MethodDefinition main, Instruction update, int stage, out Loop loop, VariableDefinition urp17_0Native = null)
        {
            loop = null;
            var code = main.Body.Instructions;
            int end = code.IndexOf(update);
            var maskCall = code.Take(end).LastOrDefault(i => i.Operand is MethodReference m
                && m.Name == "GetBatchLayerMask" && m.DeclaringType.FullName == "UnityEngine.Rendering.OcclusionTestMethods");
            if (maskCall == null || Next(maskCall)?.OpCode != OpCodes.Stloc) return false;
            var maskStore = Next(maskCall);
            VariableDefinition native;
            Instruction countLoad;
            if (urp17_0Native != null)
            {
                native = urp17_0Native;
                countLoad = code.Take(code.IndexOf(maskCall)).LastOrDefault(i => i.OpCode == OpCodes.Ldloc
                    && i.Operand == native && Next(i)?.OpCode == OpCodes.Brtrue);
            }
            else
            {
                var nativeStore = code.Take(code.IndexOf(maskCall)).LastOrDefault(i => i.OpCode == OpCodes.Stloc
                    && i.Operand is VariableDefinition v && v.VariableType.MetadataType == MetadataType.Boolean);
                if (nativeStore == null || Previous(nativeStore)?.OpCode != OpCodes.Ceq) return false;
                native = (VariableDefinition)nativeStore.Operand;
                countLoad = Next(nativeStore);
            }
            if (countLoad?.OpCode != OpCodes.Ldloc || countLoad.Operand != native || Next(countLoad)?.OpCode != OpCodes.Brtrue) return false;
            var countStore = code.Skip(code.IndexOf(countLoad)).FirstOrDefault(i => i.OpCode == OpCodes.Stloc);
            if (!(countStore?.Operand is VariableDefinition count) || count.VariableType.MetadataType != MetadataType.Int32) return false;
            var finalTest = code.Skip(end + 1).FirstOrDefault(i => i.Operand is MethodReference m
                && m.DeclaringType.FullName == RendererType && m.Name == "InstanceOcclusionTest");
            var increment = Next(finalTest);
            var sequence = new List<Instruction>();
            for (var p = increment; p != null && sequence.Count < 7; p = Next(p)) sequence.Add(p);
            if (sequence.Count != 7 || sequence[0].OpCode != OpCodes.Ldloc
                || sequence[1].OpCode != OpCodes.Ldc_I4 || (int)sequence[1].Operand != 1
                || sequence[2].OpCode != OpCodes.Add || sequence[3].OpCode != OpCodes.Stloc
                || sequence[4].OpCode != OpCodes.Ldloc || sequence[5].OpCode != OpCodes.Ldloc
                || sequence[6].OpCode != OpCodes.Blt) return false;
            var iteration = (VariableDefinition)sequence[0].Operand;
            if (sequence[3].Operand != iteration || sequence[4].Operand != iteration || sequence[5].Operand != count) return false;
            var start = sequence[6].Operand as Instruction;
            if (start == null || start.OpCode != OpCodes.Ldc_I4 || (int)start.Operand != -1
                || Next(start) != maskStore && !(Next(start)?.OpCode == OpCodes.Stloc && Next(start).Operand == maskStore.Operand)) return false;
            var nativeBranch = Next(Next(Next(start)));
            if (nativeBranch?.OpCode != OpCodes.Brfalse || nativeBranch.Operand != Next(maskStore)) return false;
            if (Next(update)?.OpCode != OpCodes.Ldloc || Next(update).Operand != iteration
                || Next(Next(update))?.OpCode != OpCodes.Brfalse || Next(Next(update)).Operand != increment) return false;
            var depthEnd = Previous(update);
            Instruction[] depth;
            if (stage == 0 && depthEnd?.OpCode == OpCodes.Ldloc && depthEnd.Operand is VariableDefinition texture
                && texture.VariableType.FullName == TextureType)
                depth = new[] { Instruction.Create(OpCodes.Ldloc, texture) };
            else if (stage != 0 && depthEnd?.Operand is MethodReference getter && getter.Name == "get_activeDepthTexture"
                && Previous(depthEnd)?.OpCode == OpCodes.Ldloc)
                depth = new[] { Instruction.Create(OpCodes.Ldloc, (VariableDefinition)Previous(depthEnd).Operand), Instruction.Create(OpCodes.Callvirt, getter) };
            else return false;
            int first = code.IndexOf(start);
            var renders = code.Skip(first).Take(end - first).Select(i => i.Operand).OfType<MethodReference>()
                .Where(m => m.Name == "Render" || m.Name == "DepthNormalPrepassRender").ToArray();
            if (stage == 0 && !(renders.Any(m => m.Name == "DepthNormalPrepassRender") && renders.Any(m => m.DeclaringType.Name == "DepthOnlyPass"))) return false;
            if (stage == 1 && !(renders.Count(m => m.DeclaringType.Name == "GBufferPass") == 1
                && renders.All(m => m.DeclaringType.Name == "GBufferPass" || m.DeclaringType.Name == "XRQuadViewPrepass"))) return false;
            if (stage == 2 && !(renders.Any(m => m.DeclaringType.Name == "DrawObjectsPass") && renders.Any(m => m.DeclaringType.Name == "DrawObjectsWithRenderingLayersPass"))) return false;
            loop = new Loop { Stage = stage, Native = native, Iteration = iteration, Mask = (VariableDefinition)maskStore.Operand,
                CountLoad = countLoad, BeforeRaster = Next(maskStore), Increment = increment, Depth = depth };
            return true;
        }

        static void InstallBegin(MethodDefinition method, Instruction insertion, ParameterDefinition graph, MethodReference frame,
            VariableDefinition depthPolicy, MethodReference deferred, MethodReference begin, VariableDefinition[] active,
            ParameterDefinition renderStages, FieldReference drawOpaque)
        {
            var opaque = Instruction.Create(OpCodes.Nop);
            var forward = Instruction.Create(OpCodes.Nop);
            var done = Instruction.Create(OpCodes.Nop);
            var code = new List<Instruction>();
            foreach (var stage in active)
            {
                code.Add(Instruction.Create(OpCodes.Ldc_I4_0));
                code.Add(Instruction.Create(OpCodes.Stloc, stage));
            }
            code.Add(Instruction.Create(OpCodes.Ldloc, depthPolicy));
            code.Add(Instruction.Create(OpCodes.Brfalse, opaque));
            for (int stage = 0; stage != 3; ++stage)
            {
                if (stage == 1)
                {
                    code.Add(opaque);
                    if (renderStages != null)
                    {
                        code.Add(Instruction.Create(OpCodes.Ldarg, renderStages));
                        code.Add(Instruction.Create(OpCodes.Ldfld, drawOpaque));
                        code.Add(Instruction.Create(OpCodes.Brfalse, done));
                    }
                    code.Add(Instruction.Create(OpCodes.Ldarg_0));
                    code.Add(Instruction.Create(OpCodes.Call, deferred));
                    code.Add(Instruction.Create(OpCodes.Brfalse, forward));
                }
                if (stage == 2) code.Add(forward);
                code.Add(Instruction.Create(OpCodes.Ldarg, graph));
                code.Add(Instruction.Create(OpCodes.Ldarg_0));
                code.Add(Instruction.Create(OpCodes.Call, frame));
                code.Add(Instruction.Create(OpCodes.Ldc_I4, stage));
                code.Add(Instruction.Create(OpCodes.Call, begin));
                code.Add(Instruction.Create(OpCodes.Stloc, active[stage]));
                if (stage != 2) code.Add(Instruction.Create(OpCodes.Br, done));
            }
            code.Add(done);
            InsertBefore(method, insertion, code);
        }

        static void InstallLoop(MethodDefinition method, Loop loop, ParameterDefinition graph, MethodReference frame,
            VariableDefinition active, MethodReference phase, MethodReference mask)
        {
            var il = method.Body.GetILProcessor();
            var activeLoad = Instruction.Create(OpCodes.Ldloc, active);
            il.InsertAfter(loop.CountLoad, activeLoad);
            il.InsertAfter(activeLoad, Instruction.Create(OpCodes.Or));

            var before = new List<Instruction>
            {
                Instruction.Create(OpCodes.Ldloc, loop.Mask), Instruction.Create(OpCodes.Ldloc, loop.Native),
                Instruction.Create(OpCodes.Ldloc, active), Instruction.Create(OpCodes.Ldloc, loop.Iteration),
                Instruction.Create(OpCodes.Call, mask), Instruction.Create(OpCodes.Stloc, loop.Mask),
            };
            var skipInitial = Instruction.Create(OpCodes.Nop);
            before.Add(Instruction.Create(OpCodes.Ldloc, active)); before.Add(Instruction.Create(OpCodes.Brfalse, skipInitial));
            before.Add(Instruction.Create(OpCodes.Ldloc, loop.Iteration)); before.Add(Instruction.Create(OpCodes.Brtrue, skipInitial));
            before.AddRange(PhaseCall(loop, graph, frame, phase, false));
            before.Add(skipInitial);
            InsertBefore(method, loop.BeforeRaster, before);
            var skipAfter = Instruction.Create(OpCodes.Nop);
            var after = new List<Instruction> { Instruction.Create(OpCodes.Ldloc, active), Instruction.Create(OpCodes.Brfalse, skipAfter) };
            after.AddRange(PhaseCall(loop, graph, frame, phase, true)); after.Add(skipAfter);
            InsertBefore(method, loop.Increment, after);
        }

        static IEnumerable<Instruction> PhaseCall(Loop loop, ParameterDefinition graph, MethodReference frame, MethodReference phase, bool after)
        {
            yield return Instruction.Create(OpCodes.Ldarg, graph);
            yield return Instruction.Create(OpCodes.Ldarg_0);
            yield return Instruction.Create(OpCodes.Call, frame);
            foreach (var instruction in loop.Depth)
                yield return instruction.Operand is VariableDefinition v ? Instruction.Create(instruction.OpCode, v)
                    : Instruction.Create(instruction.OpCode, (MethodReference)instruction.Operand);
            yield return Instruction.Create(OpCodes.Ldc_I4, loop.Stage);
            if (after)
            {
                yield return Instruction.Create(OpCodes.Ldloc, loop.Iteration);
                yield return Instruction.Create(OpCodes.Ldc_I4_1);
                yield return Instruction.Create(OpCodes.Add);
                yield return Instruction.Create(OpCodes.Ldloc, loop.Native);
            }
            else
            {
                yield return Instruction.Create(OpCodes.Ldc_I4_0);
                yield return Instruction.Create(OpCodes.Ldc_I4_0);
            }
            yield return Instruction.Create(OpCodes.Call, phase);
        }

        sealed class Reader
        {
            internal MethodDefinition Method;
            internal ParameterDefinition Graph, Frame;
            internal VariableDefinition Builder;
            internal Instruction Insertion;
        }

        static bool TryFindReader(ModuleDefinition module, string name, out Reader reader)
        {
            reader = null;
            var type = module.Types.SingleOrDefault(t => t.Name == name);
            var methods = type?.Methods.Where(m => m.Name == "Render" && m.HasBody
                && m.Parameters.Any(p => p.ParameterType.FullName == GraphType)).ToArray();
            if (methods == null || methods.Length != 1) return false;
            var method = methods[0];
            method.Body.SimplifyMacros();
            var starts = method.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "AddRasterRenderPass").ToArray();
            if (starts.Length != 1 || Next(starts[0])?.OpCode != OpCodes.Stloc) return false;
            var builder = (VariableDefinition)Next(starts[0]).Operand;
            if (builder.VariableType.FullName != "UnityEngine.Rendering.RenderGraphModule.IRasterRenderGraphBuilder") return false;
            var frame = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == FrameType);
            var graph = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == GraphType);
            if (frame == null || graph == null || !method.Body.Instructions.Any(i => i.Operand is MethodReference m && m.Name == "UseRendererList")) return false;
            reader = new Reader { Method = method, Frame = frame, Graph = graph, Builder = builder, Insertion = Next(Next(starts[0])) };
            return true;
        }

        static MethodReference ImportBridge(ModuleDefinition module, TypeDefinition bridge, string name, string result, params string[] parameters)
        {
            var method = bridge.Methods.SingleOrDefault(m => m.Name == name && m.IsPublic && m.IsStatic
                && m.ReturnType.FullName == result && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters));
            return method == null ? null : module.ImportReference(method);
        }

        static void InsertBefore(MethodDefinition method, Instruction insertion, IEnumerable<Instruction> additions)
        {
            var list = additions.ToArray();
            foreach (var current in method.Body.Instructions)
            {
                if (current.Operand == insertion) current.Operand = list[0];
                else if (current.Operand is Instruction[] targets)
                    for (int i = 0; i < targets.Length; ++i) if (targets[i] == insertion) targets[i] = list[0];
            }
            foreach (var handler in method.Body.ExceptionHandlers)
            {
                if (handler.TryStart == insertion) handler.TryStart = list[0];
                if (handler.HandlerStart == insertion) handler.HandlerStart = list[0];
                if (handler.FilterStart == insertion) handler.FilterStart = list[0];
            }
            var processor = method.Body.GetILProcessor();
            foreach (var instruction in list) processor.InsertBefore(insertion, instruction);
        }

        static Instruction[] Calls(MethodDefinition method, string type, string name)
            => method.Body.Instructions.Where(i => i.Operand is MethodReference m && m.DeclaringType.FullName == type && m.Name == name
                && (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)).ToArray();
        static Instruction Next(Instruction instruction)
        {
            instruction = instruction?.Next;
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction.Next;
            return instruction;
        }
        static Instruction Previous(Instruction instruction)
        {
            instruction = instruction?.Previous;
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction.Previous;
            return instruction;
        }
        static bool IsBridgeCall(Instruction instruction) => instruction.Operand is MethodReference method && method.DeclaringType.FullName == BridgeType;
        static ILPostProcessResult Unchanged(string reason) =>
            CodeGenHelpers.Warning("BRGIR URP retest adapter was not installed: " + reason + " Original URP assembly retained.");
    }
}
