using System;
using System.Linq;
using UnityEngine;

namespace SimulationFidelity
{
    public static class ProcedureMethodEvents
    {
        internal static event Action<object, string, bool> Observed;
        [ThreadStatic] internal static object Argument;
        public static void NotifyContact(object receiver, string method, bool entering, object argument)
        {
            var previous = Argument;
            try { Argument = argument; Notify(receiver, method, entering); }
            finally { Argument = previous; }
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Observed = null;
        // Injected hooks are dormant outside capture and must not throw into gameplay.
        public static void Notify(object receiver, string method, bool entering)
        {
            if (Observed == null) return;
            try { Observed(receiver, method, entering); }
            catch (Exception exception) { Debug.LogWarning("XFAM method observer: " + exception.Message); }
        }
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<System.Reflection.Assembly,
            System.Collections.Generic.HashSet<string>> capabilities = new();

        public static bool HasHook(Type receiverType, string method)
        {
            if (string.IsNullOrEmpty(method)) return false;
            for (var type = receiverType; type != null; type = type.BaseType)
            {
                if (!method.StartsWith(type.FullName + "::", StringComparison.Ordinal)) continue;
                return capabilities.GetOrAdd(type.Assembly, assembly => new System.Collections.Generic.HashSet<string>(
                    assembly.GetCustomAttributesData().Where(attribute =>
                        attribute.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
                        attribute.ConstructorArguments.Count == 2 &&
                        (string)attribute.ConstructorArguments[0].Value == "XFAM.HookedMethod")
                    .Select(attribute => (string)attribute.ConstructorArguments[1].Value), StringComparer.Ordinal)).Contains(method);
            }
            return false;
        }

        public static bool IsInstrumented(Type type) => type.Assembly.GetCustomAttributesData().Any(attribute =>
            attribute.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
            attribute.ConstructorArguments.Count == 2 &&
            (string)attribute.ConstructorArguments[0].Value == "XFAM.MethodInstrumentation");
    }
}
