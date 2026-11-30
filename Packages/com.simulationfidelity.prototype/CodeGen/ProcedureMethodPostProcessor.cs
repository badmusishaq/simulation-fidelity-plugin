using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Unity.CompilationPipeline.Common.ILPostProcessing;
using Unity.CompilationPipeline.Common.Diagnostics;

namespace SimulationFidelity.CodeGen
{
    // Editor-only observation hooks. Original methods/fields and source assets remain intact.
    public sealed class ProcedureMethodPostProcessor : ILPostProcessor
    {
        public override ILPostProcessor GetInstance() => this;
        public override bool WillProcess(ICompiledAssembly assembly) => assembly.Defines.Contains("UNITY_EDITOR") &&
            !assembly.Name.StartsWith("Unity", StringComparison.Ordinal) &&
            !assembly.Name.StartsWith("SimulationFidelity", StringComparison.Ordinal);

        public override ILPostProcessResult Process(ICompiledAssembly compiled)
        {
            if (!WillProcess(compiled)) return null;
            try
            {
                var resolver = new DefaultAssemblyResolver();
                foreach (var directory in compiled.References.Select(Path.GetDirectoryName).Distinct()) resolver.AddSearchDirectory(directory);
                using var pe = new MemoryStream(compiled.InMemoryAssembly.PeData);
                using var symbols = new MemoryStream(compiled.InMemoryAssembly.PdbData);
                using var assembly = AssemblyDefinition.ReadAssembly(pe, new ReaderParameters {
                    AssemblyResolver = resolver, ReadSymbols = symbols.Length > 0, SymbolStream = symbols,
                    SymbolReaderProvider = symbols.Length > 0 ? new PortablePdbReaderProvider() : null });
                var module = assembly.MainModule;
                var methods = module.Types.SelectMany(AllTypes).SelectMany(type => type.Methods).Where(method =>
                    method.HasBody && !method.DeclaringType.IsValueType && !method.IsStatic && !method.IsConstructor && !method.HasGenericParameters &&
                    !method.DeclaringType.HasGenericParameters && method.Parameters.Count == 0 && method.ReturnType.FullName == "System.Void" &&
                    method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Stfld &&
                        instruction.Operand is FieldReference field && field.FieldType.MetadataType == MetadataType.Int32) &&
                    method.DebugInformation.SequencePoints.Any(point => point.Document.Url.Replace('\\','/').Contains("/Assets/"))).ToArray();
                if (methods.Length == 0) return null;
                if (assembly.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
                    attribute.ConstructorArguments.Count == 2 && (string)attribute.ConstructorArguments[0].Value == "XFAM.MethodInstrumentation")) return null;
                var runtime = module.AssemblyReferences.FirstOrDefault(reference => reference.Name == "SimulationFidelity.Runtime");
                if (runtime == null) { runtime = new AssemblyNameReference("SimulationFidelity.Runtime", new Version(0,0,0,0)); module.AssemblyReferences.Add(runtime); }
                var hookType = new TypeReference("SimulationFidelity", "ProcedureMethodEvents", module, runtime);
                var hook = new MethodReference("Notify", module.TypeSystem.Void, hookType) { HasThis = false };
                hook.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
                hook.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                hook.Parameters.Add(new ParameterDefinition(module.TypeSystem.Boolean));
                foreach (var method in methods)
                {
                    var il = method.Body.GetILProcessor();
                    // Added instructions can push short branches outside their signed-byte range.
                    foreach (var instruction in method.Body.Instructions)
                        if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
                        {
                            var name = instruction.OpCode.Name.Substring(0, instruction.OpCode.Name.Length - 2);
                            instruction.OpCode = (OpCode)typeof(OpCodes).GetFields().First(field =>
                                field.FieldType == typeof(OpCode) && ((OpCode)field.GetValue(null)).Name == name).GetValue(null);
                        }
                    var first = method.Body.Instructions[0];
                    Emit(il, first, hook, method.DeclaringType.FullName.Replace('/', '+') + "::" + method.Name, true);
                    // Preserve branch targets to return instructions by replacing the ret itself.
                    foreach (var ret in method.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToArray())
                    {
                        ret.OpCode = OpCodes.Ldarg_0;
                        ret.Operand = null;
                        var name = il.Create(OpCodes.Ldstr, method.DeclaringType.FullName.Replace('/', '+') + "::" + method.Name);
                        il.InsertAfter(ret, name);
                        var exit = il.Create(OpCodes.Ldc_I4_0); il.InsertAfter(name, exit);
                        var call = il.Create(OpCodes.Call, hook); il.InsertAfter(exit, call);
                        il.InsertAfter(call, il.Create(OpCodes.Ret));
                    }
                    method.Body.MaxStackSize = Math.Max(method.Body.MaxStackSize, 3);
                }
                var metadataType = new TypeReference("System.Reflection", "AssemblyMetadataAttribute", module, module.TypeSystem.Object.Scope);
                var metadataCtor = new MethodReference(".ctor", module.TypeSystem.Void, metadataType) { HasThis = true };
                metadataCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                metadataCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                var marker = new CustomAttribute(metadataCtor);
                marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "XFAM.MethodInstrumentation"));
                marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "1"));
                assembly.CustomAttributes.Add(marker);
                using var output = new MemoryStream(); using var pdb = new MemoryStream();
                assembly.Write(output, new WriterParameters { WriteSymbols = symbols.Length > 0, SymbolStream = pdb,
                    SymbolWriterProvider = symbols.Length > 0 ? new PortablePdbWriterProvider() : null });
                return new ILPostProcessResult(new InMemoryAssembly(output.ToArray(), pdb.ToArray()), new List<DiagnosticMessage>());
            }
            catch (Exception exception)
            {
                return new ILPostProcessResult(compiled.InMemoryAssembly, new List<DiagnosticMessage>{ new DiagnosticMessage {
                    DiagnosticType = DiagnosticType.Warning, MessageData = "XFAM method observation unavailable for " + compiled.Name + ": " + exception.Message }});
            }
        }
        private static IEnumerable<TypeDefinition> AllTypes(TypeDefinition type) => new[]{type}.Concat(type.NestedTypes.SelectMany(AllTypes));
        private static void Emit(ILProcessor il, Instruction before, MethodReference hook, string name, bool entering)
        {
            il.InsertBefore(before, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(before, il.Create(OpCodes.Ldstr, name));
            il.InsertBefore(before, il.Create(entering ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            il.InsertBefore(before, il.Create(OpCodes.Call, hook));
        }
    }
}
