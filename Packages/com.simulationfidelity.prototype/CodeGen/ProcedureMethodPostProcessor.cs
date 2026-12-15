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
        // Observation hooks in Editor and Development Builds only. Source assets remain intact.
    public sealed class ProcedureMethodPostProcessor : ILPostProcessor
    {
        public override ILPostProcessor GetInstance() => this;
        public override bool WillProcess(ICompiledAssembly assembly) => (assembly.Defines.Contains("UNITY_EDITOR") || assembly.Defines.Contains("DEVELOPMENT_BUILD")) &&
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
                    !method.DeclaringType.HasGenericParameters &&
                    ((method.ReturnType.FullName == "System.Void" && (method.Parameters.Count == 0 ||
                        method.Parameters.Count == 1 && !method.Parameters[0].ParameterType.IsValueType && !method.Parameters[0].ParameterType.IsByReference ||
                        (method.Name == "OnTriggerEnter2D" && method.Parameters.Count == 1 && method.Parameters[0].ParameterType.FullName == "UnityEngine.Collider2D"))) ||
                     (method.Name == "MoveNext" && method.ReturnType.MetadataType == MetadataType.Boolean && method.DeclaringType.Name.Contains("<"))) &&
                    method.Body.Instructions.Any(instruction => (instruction.OpCode == OpCodes.Stfld &&
                        instruction.Operand is FieldReference field && (field.FieldType.MetadataType == MetadataType.Int32 || field.FieldType.MetadataType == MetadataType.Boolean || !field.FieldType.IsValueType)) ||
                        (instruction.Operand is MethodReference call && ((call.DeclaringType.FullName == "UnityEngine.Animator" && (call.Name == "Play" || call.Name == "SetBool")) ||
                        call.Name == "SetParent" || call.Name == "SetActive" || call.Name == "Instantiate" || call.Name == "Invoke" || call.Name == "set_velocity" || call.Name == "set_linearVelocity" || call.Name == "AddForce" ||
                        (call.Name == "Enqueue" && call.DeclaringType.FullName.StartsWith("System.Collections.Generic.Queue`1", StringComparison.Ordinal))))) &&
                    method.DebugInformation.SequencePoints.Any(point => point.Document.Url.Replace('\\','/').Contains("/Assets/") || point.Document.Url.Replace('\\','/').Contains("/Packages/") || point.Document.Url.Replace('\\','/').Contains("/PackageCache/"))).ToArray();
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
                var contactHook = new MethodReference("NotifyContact", module.TypeSystem.Void, hookType) { HasThis = false };
                foreach (var parameter in hook.Parameters) contactHook.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                contactHook.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
                var instrumented = new HashSet<string>(StringComparer.Ordinal);
                foreach (var method in methods)
                {
                    if (method.Name != "MoveNext" && method.DeclaringType.Methods.Count(candidate => candidate.Name == method.Name) != 1) continue;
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
                    if (method.Name == "MoveNext")
                    {
                        // Observe the resumed step at the actual integer write, not when the iterator is created or yields.
                        var outer = method.DeclaringType.Fields.FirstOrDefault(field => field.Name == "<>4__this");
                        if (outer == null) continue;
                        string coroutine = method.DeclaringType.Name.Split('>')[0].TrimStart('<');
                        string logical = outer.FieldType.FullName.Replace('/', '+') + "::" + coroutine + "#step";
                        foreach (var store in method.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Stfld &&
                            instruction.Operand is FieldReference field && field.FieldType.MetadataType == MetadataType.Int32 &&
                            field.DeclaringType.FullName == outer.FieldType.FullName).ToArray())
                        {
                            instrumented.Add(logical);
                            var field = (FieldReference)store.Operand;
                            var value = new VariableDefinition(module.TypeSystem.Int32);
                            var owner = new VariableDefinition(field.DeclaringType);
                            method.Body.Variables.Add(value); method.Body.Variables.Add(owner); method.Body.InitLocals = true;
                            // Keep the original branch target: the replacement instruction starts the hook sequence.
                            store.OpCode = OpCodes.Stloc; store.Operand = value;
                            var tail = store;
                            Action<Instruction> add = instruction => { il.InsertAfter(tail, instruction); tail = instruction; };
                            add(il.Create(OpCodes.Stloc, owner));
                            add(il.Create(OpCodes.Ldloc, owner)); add(il.Create(OpCodes.Ldstr, logical)); add(il.Create(OpCodes.Ldc_I4_1)); add(il.Create(OpCodes.Call, hook));
                            add(il.Create(OpCodes.Ldloc, owner)); add(il.Create(OpCodes.Ldloc, value)); add(il.Create(OpCodes.Stfld, field));
                            add(il.Create(OpCodes.Ldloc, owner)); add(il.Create(OpCodes.Ldstr, logical)); add(il.Create(OpCodes.Ldc_I4_0)); add(il.Create(OpCodes.Call, hook));
                        }
                        method.Body.MaxStackSize = Math.Max(method.Body.MaxStackSize, 4);
                        continue;
                    }
                    bool contact = method.Parameters.Count == 1;
                    string logicalName = method.DeclaringType.FullName.Replace('/', '+') + "::" + method.Name;
                    instrumented.Add(logicalName);
                    Emit(il, first, contact ? contactHook : hook, logicalName, true, contact);
                    // Preserve branch targets to return instructions by replacing the ret itself.
                    foreach (var ret in method.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToArray())
                    {
                        ret.OpCode = OpCodes.Ldarg_0;
                        ret.Operand = null;
                        var name = il.Create(OpCodes.Ldstr, method.DeclaringType.FullName.Replace('/', '+') + "::" + method.Name);
                        il.InsertAfter(ret, name);
                        var exit = il.Create(OpCodes.Ldc_I4_0); il.InsertAfter(name, exit);
                        var previous = exit;
                        if (contact) { previous = il.Create(OpCodes.Ldarg_1); il.InsertAfter(exit, previous); }
                        var call = il.Create(OpCodes.Call, contact ? contactHook : hook); il.InsertAfter(previous, call);
                        il.InsertAfter(call, il.Create(OpCodes.Ret));
                    }
                    method.Body.MaxStackSize = Math.Max(method.Body.MaxStackSize, 4);
                }
                var metadataType = new TypeReference("System.Reflection", "AssemblyMetadataAttribute", module, module.TypeSystem.Object.Scope);
                var metadataCtor = new MethodReference(".ctor", module.TypeSystem.Void, metadataType) { HasThis = true };
                metadataCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                metadataCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
                var marker = new CustomAttribute(metadataCtor);
                marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "XFAM.MethodInstrumentation"));
                marker.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "1"));
                if (instrumented.Count == 0) return null;
                assembly.CustomAttributes.Add(marker);
                foreach (string method in instrumented.OrderBy(value => value, StringComparer.Ordinal))
                {
                    var capability = new CustomAttribute(metadataCtor);
                    capability.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, "XFAM.HookedMethod"));
                    capability.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, method));
                    assembly.CustomAttributes.Add(capability);
                }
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
        private static void Emit(ILProcessor il, Instruction before, MethodReference hook, string name, bool entering, bool contact = false)
        {
            il.InsertBefore(before, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(before, il.Create(OpCodes.Ldstr, name));
            il.InsertBefore(before, il.Create(entering ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            if (contact) il.InsertBefore(before, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(before, il.Create(OpCodes.Call, hook));
        }
    }
}
