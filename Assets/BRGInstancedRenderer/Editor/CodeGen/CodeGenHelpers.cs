// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Unity.CompilationPipeline.Common.Diagnostics;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace BRGInstancedRenderer.CodeGen
{
    static class CodeGenHelpers
    {
        public static AssemblyDefinition Read(ICompiledAssembly input, IAssemblyResolver resolver)
        {
            var pdb = input.InMemoryAssembly.PdbData;
            bool symbols = pdb != null && pdb.Length > 0;
            return AssemblyDefinition.ReadAssembly(new MemoryStream(input.InMemoryAssembly.PeData), new ReaderParameters
            {
                AssemblyResolver = resolver,
                InMemory = true,
                ReadSymbols = symbols,
                SymbolReaderProvider = symbols ? new PortablePdbReaderProvider() : null,
                SymbolStream = symbols ? new MemoryStream(pdb) : null,
            });
        }

        public static ILPostProcessResult Write(AssemblyDefinition assembly, List<DiagnosticMessage> diagnostics)
        {
            bool symbols = assembly.MainModule.HasSymbols;
            using (var pe = new MemoryStream())
            using (var pdb = new MemoryStream())
            {
                assembly.Write(pe, new WriterParameters
                {
                    WriteSymbols = symbols,
                    SymbolWriterProvider = symbols ? new PortablePdbWriterProvider() : null,
                    SymbolStream = symbols ? pdb : null,
                });
                return new ILPostProcessResult(new InMemoryAssembly(pe.ToArray(), pdb.ToArray()), diagnostics);
            }
        }

        public static ILPostProcessResult Warning(string message) =>
            new ILPostProcessResult(null, new List<DiagnosticMessage>
            {
                new DiagnosticMessage { DiagnosticType = DiagnosticType.Warning, MessageData = message },
            });

        public static TypeDefinition FindType(ModuleDefinition module, string name) =>
            module.GetType(name) ?? module.ExportedTypes.FirstOrDefault(type => type.FullName == name)?.Resolve();

        public static void AddMarker(TypeDefinition type, string name, int version, MethodReference preserve)
        {
            var marker = new FieldDefinition(name,
                FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
                type.Module.TypeSystem.Int32) { Constant = version };
            marker.CustomAttributes.Add(new CustomAttribute(type.Module.ImportReference(preserve)));
            type.Fields.Add(marker);
        }

        public sealed class ReferenceResolver : IAssemblyResolver
        {
            private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, AssemblyDefinition> _assemblies = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);

            public ReferenceResolver(IEnumerable<string> references)
            {
                foreach (var path in references)
                    _paths[Path.GetFileNameWithoutExtension(path)] = path;
            }

            public AssemblyDefinition Resolve(AssemblyNameReference name) => Resolve(name, new ReaderParameters());

            public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
            {
                if (_assemblies.TryGetValue(name.Name, out var assembly)) return assembly;
                if (!_paths.TryGetValue(name.Name, out var path)) throw new AssemblyResolutionException(name);
                assembly = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = this, InMemory = true });
                _assemblies.Add(name.Name, assembly);
                return assembly;
            }

            public void Dispose()
            {
                foreach (var assembly in _assemblies.Values) assembly.Dispose();
                _assemblies.Clear();
            }
        }
    }
}
