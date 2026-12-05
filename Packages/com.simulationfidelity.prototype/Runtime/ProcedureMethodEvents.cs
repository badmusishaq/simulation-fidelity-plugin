#if UNITY_EDITOR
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
        public static bool IsInstrumented(Type type) => type.Assembly.GetCustomAttributesData().Any(attribute =>
            attribute.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" &&
            attribute.ConstructorArguments.Count == 2 &&
            (string)attribute.ConstructorArguments[0].Value == "XFAM.MethodInstrumentation");
    }
}
#endif
