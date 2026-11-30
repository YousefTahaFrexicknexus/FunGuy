// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

namespace BRGInstancedRenderer.CodeGen
{
    public sealed partial class URPRetestILPostProcessor
    {
        const string ScriptableRendererType = "UnityEngine.Rendering.Universal.ScriptableRenderer";
        const string ContextType = "UnityEngine.Rendering.ScriptableRenderContext";
        const string CameraDataType = "UnityEngine.Rendering.Universal.UniversalCameraData";
        const string CompatibilityMarkerName = "BRGIRCompatibilityRetestHookVersion";

        static void InstallAdditionalAdapters(ModuleDefinition module, TypeDefinition renderer, TypeDefinition bridge, MethodReference preserve)
        {
            InstallDepthSampling(module, renderer, bridge);
            var scriptable = module.GetType(ScriptableRendererType);
            var execute = scriptable?.Methods.SingleOrDefault(m => m.Name == "ExecuteRenderPass" && m.HasBody);
            if (execute == null) return;
            var frame = scriptable.Methods.SingleOrDefault(m => m.Name == "get_frameData" && m.ReturnType.FullName == FrameType);
            var current = scriptable.Fields.SingleOrDefault(f => f.Name == "current" && f.IsStatic);
            var attachments = scriptable.Methods.SingleOrDefault(m => m.Name == "SetRenderPassAttachments" && m.HasBody);
            if (frame == null || current == null || attachments == null || execute.Parameters.Count != 4
                || execute.Parameters[0].ParameterType.FullName != ContextType
                || execute.Parameters[1].ParameterType.Name != "ScriptableRenderPass"
                || execute.Parameters[2].ParameterType.FullName != CameraDataType)
                throw new InvalidOperationException("The compatibility raster entry point is unsupported.");

            var begin = RequireBridge(module, bridge, "TryBeginCompatibilityStage", "System.Boolean", "System.Object", "System.Object");
            var phase = RequireBridge(module, bridge, "InvokeCompatibilityPhase", "System.Void", ContextType, "System.Object", "System.Object", "System.Int32");
            var end = RequireBridge(module, bridge, "EndCompatibilityStage", "System.Void");
            var filter = RequireBridge(module, bridge, "FilterCompatibilitySettings", "UnityEngine.Rendering.FilteringSettings", "UnityEngine.Rendering.FilteringSettings");
            var mask = RequireBridge(module, bridge, "GetCompatibilityBatchLayerMask", "System.UInt32", "System.UInt32");
            var clear = RequireBridge(module, bridge, "GetCompatibilityClearFlags", "UnityEngine.Rendering.ClearFlag", "UnityEngine.Rendering.ClearFlag");
            var storeAction = RequireBridge(module, bridge, "GetCompatibilityStoreAction", "UnityEngine.Rendering.RenderBufferStoreAction", "UnityEngine.Rendering.RenderBufferStoreAction");
            var native = RequireBridge(module, bridge, "FilterCompatibilityNativePass", "System.Boolean", "System.Boolean", "System.Object");
            var recovering = RequireBridge(module, bridge, "get_IsCompatibilityRecovery", "System.Boolean");

            InstallCompatibilityWrapper(execute, frame, begin, phase, end);
            foreach (string name in new[] { "DepthOnlyPass", "DepthNormalOnlyPass", "GBufferPass", "DrawObjectsPass" })
            {
                var pass = module.Types.Single(t => t.Name == name);
                int count = 0;
                foreach (var method in pass.Methods.Where(m => m.HasBody))
                {
                    method.Body.SimplifyMacros();
                    foreach (var load in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldfld
                        && i.Operand is FieldReference f && f.Name == "m_FilteringSettings").ToArray())
                    {
                        method.Body.GetILProcessor().InsertAfter(load, Instruction.Create(OpCodes.Call, filter));
                        ++count;
                    }
                    foreach (var call in method.Body.Instructions.Where(i => i.Operand is MethodReference m
                        && m.Name == "set_batchLayerMask" && m.DeclaringType.FullName == "UnityEngine.Rendering.FilteringSettings").ToArray())
                        InsertBefore(method, call, new[] { Instruction.Create(OpCodes.Call, mask) });
                    method.Body.OptimizeMacros();
                }
                if (count == 0) throw new InvalidOperationException("Compatibility filtering is unavailable for " + name + ".");
            }

            attachments.Body.SimplifyMacros();
            var clears = attachments.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "get_clearFlag").ToArray();
            if (clears.Length == 0) throw new InvalidOperationException("Compatibility attachment clears are unsupported.");
            foreach (var call in clears) attachments.Body.GetILProcessor().InsertAfter(call, Instruction.Create(OpCodes.Call, clear));
            foreach (var call in attachments.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "get_depthStoreAction").ToArray())
                attachments.Body.GetILProcessor().InsertAfter(call, Instruction.Create(OpCodes.Call, storeAction));
            foreach (var call in attachments.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "get_colorStoreActions").ToArray())
            {
                var element = Next(Next(call));
                if (element?.OpCode != OpCodes.Ldelem_I4) throw new InvalidOperationException("Compatibility color stores are unsupported.");
                attachments.Body.GetILProcessor().InsertAfter(element, Instruction.Create(OpCodes.Call, storeAction));
            }
            attachments.Body.OptimizeMacros();

            var gbuffer = module.Types.Single(t => t.Name == "GBufferPass");
            foreach (var method in gbuffer.Methods.Where(m => m.HasBody))
            {
                method.Body.SimplifyMacros();
                foreach (var overlay in method.Body.Instructions.Where(i => i.Operand is MethodReference m && m.Name == "get_IsOverlay").ToArray())
                {
                    var branch = Next(overlay);
                    if (branch?.OpCode != OpCodes.Brfalse || !(branch.Operand is Instruction skip))
                        throw new InvalidOperationException("Compatibility GBuffer stencil clear is unsupported.");
                    InsertBefore(method, Next(branch), new[] { Instruction.Create(OpCodes.Call, recovering), Instruction.Create(OpCodes.Brtrue, skip) });
                }
                method.Body.OptimizeMacros();
            }

            var getFrame = new MethodDefinition("BRGIRGetCurrentFrameData", MethodAttributes.Assembly | MethodAttributes.Static, module.TypeSystem.Object);
            scriptable.Methods.Add(getFrame);
            var present = Instruction.Create(OpCodes.Call, frame);
            foreach (var instruction in new[] { Instruction.Create(OpCodes.Ldsfld, current), Instruction.Create(OpCodes.Dup),
                Instruction.Create(OpCodes.Brtrue, present), Instruction.Create(OpCodes.Pop), Instruction.Create(OpCodes.Ldnull),
                Instruction.Create(OpCodes.Ret), present, Instruction.Create(OpCodes.Ret) }) getFrame.Body.Instructions.Add(instruction);
            foreach (var method in module.Types.SelectMany(t => t.Methods).Where(m => m.HasBody && !m.IsConstructor).ToArray())
            {
                var loads = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldfld
                    && i.Operand is FieldReference f && (f.Name == "useRenderPassEnabled" && f.DeclaringType.FullName == ScriptableRendererType
                        || f.Name == "m_CopyResolvedDepth" && method.DeclaringType.Name == "CopyDepthPass" && method.Name == "Execute")).ToArray();
                if (loads.Length == 0) continue;
                method.Body.SimplifyMacros();
                foreach (var load in loads) InsertBefore(method, load.Next, new[] { Instruction.Create(OpCodes.Call, getFrame), Instruction.Create(OpCodes.Call, native) });
                method.Body.OptimizeMacros();
            }
            var fetch = module.Types.Single(t => t.Name == "DeferredLights").Methods.Single(m => m.Name == "get_UseFramebufferFetch");
            fetch.Body.SimplifyMacros();
            foreach (var ret in fetch.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
                InsertBefore(fetch, ret, new[] { Instruction.Create(OpCodes.Call, getFrame), Instruction.Create(OpCodes.Call, native) });
            fetch.Body.OptimizeMacros();
            CodeGenHelpers.AddMarker(renderer, CompatibilityMarkerName, 1, preserve);
        }

        static void InstallDepthSampling(ModuleDefinition module, TypeDefinition renderer, TypeDefinition bridge)
        {
            int count = 0;
            foreach (var method in renderer.Methods.Where(m => m.HasBody))
            {
                if (method.Name != "CreateIntermediateCameraDepthAttachment" && method.Name != "CreateRenderGraphCameraRenderTargets"
                    && method.Name != "CreateCameraRenderTarget") continue;
                method.Body.SimplifyMacros();
                var store = method.Body.Instructions.LastOrDefault(i => i.Operand is MethodReference m && m.Name == "set_bindMS"
                    || i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "bindTextureMS");
                if (store == null) continue;
                var address = method.Body.Instructions.Take(method.Body.Instructions.IndexOf(store)).LastOrDefault(i => i.OpCode == OpCodes.Ldloca
                    && i.Operand is VariableDefinition v && (v.VariableType.Name == "TextureDesc" || v.VariableType.Name == "RenderTextureDescriptor"));
                if (address?.OpCode != OpCodes.Ldloca || !(address.Operand is VariableDefinition descriptor))
                    throw new InvalidOperationException("The depth sampling descriptor is unsupported in " + method.Name + ".");
                var camera = method.Parameters.SingleOrDefault(p => p.ParameterType.FullName == CameraDataType);
                var cameraLocal = camera == null ? method.Body.Variables.SingleOrDefault(v => v.VariableType.FullName == CameraDataType) : null;
                if (camera == null && cameraLocal == null) throw new InvalidOperationException("The depth sampling camera is unavailable.");
                string name = descriptor.VariableType.Name == "TextureDesc" ? "ConfigureDepthTextureDesc" : "ConfigureDepthDescriptor";
                var configure = RequireBridge(module, bridge, name, "System.Void", descriptor.VariableType.FullName + "&", "System.Object");
                InsertBefore(method, store.Next, new[] { Instruction.Create(OpCodes.Ldloca, descriptor), camera != null
                    ? Instruction.Create(OpCodes.Ldarg, camera) : Instruction.Create(OpCodes.Ldloc, cameraLocal), Instruction.Create(OpCodes.Call, configure) });
                method.Body.OptimizeMacros();
                ++count;
            }
            int expected = renderer.Methods.Any(m => m.Name == "CreateCameraRenderTarget" && m.HasBody) ? 2 : 1;
            if (count != expected) throw new InvalidOperationException("The multisample depth allocation hooks are incomplete.");
        }

        static MethodReference RequireBridge(ModuleDefinition module, TypeDefinition bridge, string name, string result, params string[] parameters)
            => ImportBridge(module, bridge, name, result, parameters)
                ?? throw new InvalidOperationException("The URP retest bridge is missing " + name + ".");

        static void InstallCompatibilityWrapper(MethodDefinition execute, MethodReference frame, MethodReference begin, MethodReference phase, MethodReference end)
        {
            execute.Body.SimplifyMacros();
            var helper = new MethodDefinition("BRGIRExecuteRenderPass", MethodAttributes.Private | MethodAttributes.HideBySig, execute.ReturnType);
            foreach (var parameter in execute.Parameters)
                helper.Parameters.Add(new ParameterDefinition(parameter.Name, parameter.Attributes, parameter.ParameterType));
            execute.DeclaringType.Methods.Add(helper);
            var original = execute.Body;
            helper.Body = new MethodBody(helper) { InitLocals = original.InitLocals, MaxStackSize = original.MaxStackSize };
            foreach (var variable in original.Variables) helper.Body.Variables.Add(variable);
            foreach (var handler in original.ExceptionHandlers) helper.Body.ExceptionHandlers.Add(handler);
            foreach (var instruction in original.Instructions)
            {
                if (instruction.Operand is ParameterDefinition parameter)
                    instruction.Operand = parameter.Index == -1 ? helper.Body.ThisParameter : helper.Parameters[parameter.Index];
                helper.Body.Instructions.Add(instruction);
            }
            foreach (var point in execute.DebugInformation.SequencePoints) helper.DebugInformation.SequencePoints.Add(point);
            execute.DebugInformation.SequencePoints.Clear();
            helper.DebugInformation.Scope = execute.DebugInformation.Scope;
            execute.DebugInformation.Scope = null;
            execute.Body = new MethodBody(execute) { InitLocals = true };
            var active = new VariableDefinition(execute.Module.TypeSystem.Boolean);
            execute.Body.Variables.Add(active);
            var code = execute.Body.Instructions;
            Action<Instruction> add = i => code.Add(i);
            Action<int> emitPhase = value =>
            {
                add(Instruction.Create(OpCodes.Ldarg, execute.Parameters[0]));
                add(Instruction.Create(OpCodes.Ldarg_0)); add(Instruction.Create(OpCodes.Call, frame));
                add(Instruction.Create(OpCodes.Ldarg, execute.Parameters[1]));
                add(Instruction.Create(OpCodes.Ldc_I4, value)); add(Instruction.Create(OpCodes.Call, phase));
            };
            Action emitRaster = () =>
            {
                add(Instruction.Create(OpCodes.Ldarg_0));
                foreach (var parameter in execute.Parameters) add(Instruction.Create(OpCodes.Ldarg, parameter));
                add(Instruction.Create(OpCodes.Call, helper));
            };
            var firstRaster = Instruction.Create(OpCodes.Nop);
            var done = Instruction.Create(OpCodes.Nop);
            var finallyStart = Instruction.Create(OpCodes.Ldloc, active);
            var finallyEnd = Instruction.Create(OpCodes.Endfinally);
            var exit = Instruction.Create(OpCodes.Ret);
            add(Instruction.Create(OpCodes.Ldarg_0)); add(Instruction.Create(OpCodes.Call, frame));
            add(Instruction.Create(OpCodes.Ldarg, execute.Parameters[1])); add(Instruction.Create(OpCodes.Call, begin));
            add(Instruction.Create(OpCodes.Stloc, active));
            var start = Instruction.Create(OpCodes.Ldloc, active);
            add(start); add(Instruction.Create(OpCodes.Brfalse, firstRaster)); emitPhase(0);
            add(firstRaster); emitRaster(); add(Instruction.Create(OpCodes.Ldloc, active));
            add(Instruction.Create(OpCodes.Brfalse, done)); emitPhase(1); emitRaster(); emitPhase(2);
            add(done); add(Instruction.Create(OpCodes.Leave, exit)); add(finallyStart);
            add(Instruction.Create(OpCodes.Brfalse, finallyEnd)); add(Instruction.Create(OpCodes.Call, end));
            add(finallyEnd); add(exit);
            execute.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
            { TryStart = start, TryEnd = finallyStart, HandlerStart = finallyStart, HandlerEnd = exit });
            helper.Body.OptimizeMacros(); execute.Body.OptimizeMacros();
        }
    }
}