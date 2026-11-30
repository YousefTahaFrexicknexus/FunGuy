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
    public sealed class HDRPCrossfadeILPostProcessor : ILPostProcessor
    {
        private const string TargetAssembly = "Unity.RenderPipelines.HighDefinition.Editor";
        private const string TargetType = "UnityEditor.Rendering.HighDefinition.ShaderGraph.SurfaceSubTarget";
        private const string BuiltinType = "UnityEditor.Rendering.HighDefinition.ShaderGraph.BuiltinData";
        private const string ContextType = "UnityEditor.ShaderGraph.TargetFieldContext";
        private const string DescriptorType = "UnityEditor.ShaderGraph.FieldDescriptor";
        private const string FieldsType = "UnityEditor.ShaderGraph.Fields";
        private const string PositionType = "UnityEditor.Rendering.HighDefinition.ShaderGraph.HDStructFields/FragInputs";
        private const string MarkerName = "BRGIRCrossfadeHookVersion";
        private const int HookVersion = 1;

        public override ILPostProcessor GetInstance() => new HDRPCrossfadeILPostProcessor();

        public override bool WillProcess(ICompiledAssembly compiledAssembly) =>
            compiledAssembly.Name == TargetAssembly && compiledAssembly.Defines.Contains("UNITY_6000_0_OR_NEWER");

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
                        var target = module.GetType(TargetType);
                        if (target == null) return Unchanged("SurfaceSubTarget was not found.");
                        var methods = target.Methods.Where(m => m.Name == "GetFields").ToArray();
                        if (methods.Length != 1 || !methods[0].HasBody)
                            return Unchanged("GetFields has an unsupported signature or overload.");
                        var method = methods[0];
                        if (method.IsStatic || method.ReturnType.FullName != "System.Void"
                            || method.Parameters.Count != 1 || method.Parameters[0].ParameterType.FullName != ContextType + "&"
                            || method.Body.ExceptionHandlers.Count != 0)
                            return Unchanged("GetFields no longer matches the supported field-generation method.");
                        method.Body.SimplifyMacros();

                        var lodFields = method.Body.Instructions.Where(i => IsField(i, FieldsType, "LodCrossFade")).ToArray();
                        if (lodFields.Length != 1 || ContextStart(lodFields[0], method) == null
                            || !TryMatchCondition(NextCode(lodFields[0]), method, out var lodCondition)
                            || !IsAddField(NextCode(lodCondition)))
                            return Unchanged("The LOD crossfade field declaration is missing or ambiguous.");
                        var lodAdd = NextCode(lodCondition);
                        var marker = target.Fields.FirstOrDefault(f => f.Name == MarkerName);
                        var positionFields = method.Body.Instructions.Where(i => IsField(i, PositionType, "positionRWS")).ToArray();
                        var equivalent = positionFields.Where(i => IsEquivalentFix(i, method)).ToArray();
                        if (marker != null)
                        {
                            if (marker.IsPublic && marker.IsLiteral && marker.FieldType.FullName == "System.Int32"
                                && Equals(marker.Constant, HookVersion) && equivalent.Length == 1
                                && ReferenceEquals(ContextStart(equivalent[0], method), NextCode(lodAdd))
                                && TryMatchCondition(NextCode(equivalent[0]), method, out var condition)
                                && IsAlphaFieldStart(NextCode(NextCode(condition)), method)
                                && marker.CustomAttributes.Any(a => a.AttributeType.FullName == "UnityEngine.Scripting.PreserveAttribute"))
                                return null;
                            return Unchanged("An incomplete or conflicting automatic crossfade fix was found.");
                        }
                        if (equivalent.Length > 0) return null;
                        if (method.Body.Instructions.Count(i => IsCall(i, BuiltinType, "get_supportLodCrossFade", "System.Boolean")) != 1)
                            return Unchanged("An unrecognized crossfade condition already exists in GetFields.");
                        if (positionFields.Length == 0 || !IsAlphaFieldStart(NextCode(lodAdd), method))
                            return Unchanged("The expected crossfade, alpha-to-mask, or world-position field layout has changed.");

                        var insertion = NextCode(lodAdd);
                        var anchorStart = ContextStart(lodFields[0], method);
                        if (!HasSingleEntry(method, anchorStart, insertion))
                            return Unchanged("The crossfade field declaration has unsupported control flow.");
                        var core = module.AssemblyReferences.FirstOrDefault(r => r.Name == "UnityEngine.CoreModule");
                        if (core == null) return Unchanged("UnityEngine.CoreModule is missing.");
                        var preserve = CodeGenHelpers.FindType(resolver.Resolve(core).MainModule, "UnityEngine.Scripting.PreserveAttribute");
                        var preserveConstructor = preserve?.Methods.SingleOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0);
                        if (preserveConstructor == null) return Unchanged("The Preserve attribute is unavailable.");

                        var processor = method.Body.GetILProcessor();
                        var hook = new[]
                        {
                            Instruction.Create(OpCodes.Ldarg, method.Parameters[0]),
                            Instruction.Create(OpCodes.Ldind_Ref),
                            Instruction.Create(OpCodes.Ldsfld, (FieldReference)positionFields[0].Operand),
                            Instruction.Create(OpCodes.Ldarg, method.Body.ThisParameter),
                            Instruction.Create(OpCodes.Call, (MethodReference)PreviousCode(lodCondition).Operand),
                            Instruction.Create(OpCodes.Callvirt, (MethodReference)lodCondition.Operand),
                            Instruction.Create(OpCodes.Callvirt, (MethodReference)lodAdd.Operand),
                        };
                        foreach (var instruction in method.Body.Instructions)
                        {
                            if (ReferenceEquals(instruction.Operand, insertion)) instruction.Operand = hook[0];
                            else if (instruction.Operand is Instruction[] targets)
                                for (int i = 0; i < targets.Length; i++)
                                    if (ReferenceEquals(targets[i], insertion)) targets[i] = hook[0];
                        }
                        foreach (var instruction in hook) processor.InsertBefore(insertion, instruction);
                        method.Body.OptimizeMacros();
                        CodeGenHelpers.AddMarker(target, MarkerName, HookVersion, preserveConstructor);
                        return CodeGenHelpers.Write(assembly, new List<DiagnosticMessage>());
                    }
                }
            }
            catch (Exception error)
            {
                return Unchanged(error.GetType().Name + ": " + error.Message);
            }
        }

        private static bool IsEquivalentFix(Instruction field, MethodDefinition method)
        {
            var start = ContextStart(field, method);
            if (start == null) return false;
            if (TryMatchCondition(NextCode(field), method, out var condition))
                return IsAddField(NextCode(condition)) && HasSingleEntry(method, start, NextCode(NextCode(condition)));

            var enabled = NextCode(field);
            var add = NextCode(enabled);
            if (enabled?.OpCode != OpCodes.Ldc_I4 || !Equals(enabled.Operand, 1) || !IsAddField(add)) return false;
            var branch = PreviousCode(start);
            if (branch?.OpCode != OpCodes.Brfalse || !(branch.Operand is Instruction target)
                || !ReferenceEquals(SkipNops(target), NextCode(add))) return false;
            var conditionEnd = PreviousCode(branch);
            while (conditionEnd?.OpCode == OpCodes.Ldloc)
            {
                var store = PreviousCode(conditionEnd);
                if (store?.OpCode != OpCodes.Stloc || !ReferenceEquals(store.Operand, conditionEnd.Operand)) return false;
                conditionEnd = PreviousCode(store);
            }
            var conditionStart = PreviousCode(PreviousCode(conditionEnd));
            bool crossfadeCondition = TryMatchCondition(conditionStart, method, out var guardedCondition)
                && ReferenceEquals(guardedCondition, conditionEnd);
            if (crossfadeCondition && HasSingleEntry(method, conditionStart, NextCode(add))) return true;

            // accept the existing depth-offset requirement combined with crossfade.
            var orBranch = PreviousCode(conditionStart);
            if (orBranch?.OpCode != OpCodes.Brtrue || !(orBranch.Operand is Instruction orTarget)
                || !ReferenceEquals(SkipNops(orTarget), start)) return false;
            var orConditionEnd = PreviousCode(orBranch);
            var orConditionStart = PreviousCode(PreviousCode(orConditionEnd));
            bool depthCondition = TryMatchBuiltinBoolean(conditionStart, method, "get_depthOffset", out var depthEnd)
                && ReferenceEquals(depthEnd, conditionEnd);
            bool validOr = crossfadeCondition
                ? TryMatchBuiltinBoolean(orConditionStart, method, "get_depthOffset", out var firstEnd)
                    && ReferenceEquals(firstEnd, orConditionEnd)
                : depthCondition && TryMatchCondition(orConditionStart, method, out var firstCrossfadeEnd)
                    && ReferenceEquals(firstCrossfadeEnd, orConditionEnd);
            return validOr && HasSingleEntry(method, orConditionStart, NextCode(add));
        }

        private static bool TryMatchCondition(Instruction start, MethodDefinition method, out Instruction condition) =>
            TryMatchBuiltinBoolean(start, method, "get_supportLodCrossFade", out condition);

        private static bool TryMatchBuiltinBoolean(Instruction start, MethodDefinition method, string getter, out Instruction condition)
        {
            condition = null;
            if (start?.OpCode != OpCodes.Ldarg || !ReferenceEquals(start.Operand, method.Body.ThisParameter)) return false;
            var builtin = NextCode(start);
            var value = NextCode(builtin);
            if (!IsCall(builtin, TargetType, "get_builtinData", BuiltinType)
                || !IsCall(value, BuiltinType, getter, "System.Boolean")) return false;
            condition = value;
            return true;
        }

        private static Instruction ContextStart(Instruction field, MethodDefinition method)
        {
            var dereference = PreviousCode(field);
            var load = PreviousCode(dereference);
            return dereference?.OpCode == OpCodes.Ldind_Ref && load?.OpCode == OpCodes.Ldarg
                && ReferenceEquals(load.Operand, method.Parameters[0]) ? load : null;
        }

        private static bool IsAlphaFieldStart(Instruction instruction, MethodDefinition method)
        {
            if (instruction?.OpCode != OpCodes.Ldarg || !ReferenceEquals(instruction.Operand, method.Parameters[0])) return false;
            var dereference = NextCode(instruction);
            return dereference?.OpCode == OpCodes.Ldind_Ref && IsField(NextCode(dereference), FieldsType, "AlphaToMask");
        }

        private static bool HasSingleEntry(MethodDefinition method, Instruction start, Instruction end)
        {
            if (start == null || end == null) return false;
            var instructions = method.Body.Instructions;
            int first = instructions.IndexOf(start);
            int last = instructions.IndexOf(end);
            if (first < 0 || last <= first) return false;
            foreach (var instruction in instructions)
            {
                int from = instructions.IndexOf(instruction);
                if (instruction.Operand is Instruction target)
                {
                    int to = instructions.IndexOf(target);
                    if (to > first && to < last && (from < first || from >= last)) return false;
                }
                else if (instruction.Operand is Instruction[] targets)
                {
                    foreach (var switchTarget in targets)
                    {
                        int to = instructions.IndexOf(switchTarget);
                        if (to > first && to < last && (from < first || from >= last)) return false;
                    }
                }
            }
            return true;
        }

        private static bool IsField(Instruction instruction, string owner, string name) =>
            instruction?.OpCode == OpCodes.Ldsfld && instruction.Operand is FieldReference field
            && field.DeclaringType.FullName == owner && field.Name == name && field.FieldType.FullName == DescriptorType;

        private static bool IsCall(Instruction instruction, string owner, string name, string result) =>
            instruction != null && (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt)
            && instruction.Operand is MethodReference method && method.DeclaringType.FullName == owner
            && method.Name == name && method.ReturnType.FullName == result && method.Parameters.Count == 0;

        private static bool IsAddField(Instruction instruction) =>
            instruction?.OpCode == OpCodes.Callvirt && instruction.Operand is MethodReference method
            && method.DeclaringType.FullName == ContextType && method.Name == "AddField"
            && method.ReturnType.FullName == "System.Void" && method.Parameters.Count == 2
            && method.Parameters[0].ParameterType.FullName == DescriptorType
            && method.Parameters[1].ParameterType.FullName == "System.Boolean";

        private static Instruction SkipNops(Instruction instruction)
        {
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction.Next;
            return instruction;
        }

        private static Instruction NextCode(Instruction instruction) => SkipNops(instruction?.Next);

        private static Instruction PreviousCode(Instruction instruction)
        {
            instruction = instruction?.Previous;
            while (instruction?.OpCode == OpCodes.Nop) instruction = instruction.Previous;
            return instruction;
        }

        private static ILPostProcessResult Unchanged(string reason) =>
            CodeGenHelpers.Warning("BRGIR HDRP crossfade fix was not installed: " + reason
                + " Original HDRP assembly retained. Check Tools/BRG Instanced Renderer/HDRP/Cross Fade Fix/Check Status after recompiling.");
    }
}
