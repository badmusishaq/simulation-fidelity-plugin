using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SimulationFidelity
{
    internal sealed partial class InteractionDiscovery
    {
        private static readonly Regex LegacyRead = new Regex(
            @"\bInput\s*\.\s*Get(?:Axis(?:Raw)?|Button(?:Down|Up)?)\s*\(\s*""([^""]+)""",
            RegexOptions.CultureInvariant);
        private static readonly string[] LegacyButtons = { "positiveButton", "altPositiveButton", "negativeButton", "altNegativeButton" };
        private static readonly Regex DirectRead = new Regex(
            @"\bInput\s*\.\s*Get(?:(?:Key(?:Down|Up)?)\s*\(\s*(?:KeyCode\.([A-Za-z0-9_]+)|""([^""]+)"")|MouseButton(?:Down|Up)?\s*\(\s*([0-6]))",
            RegexOptions.CultureInvariant);
        private static readonly Regex PointerRead = new Regex(@"\bInput\s*\.\s*(mousePosition|mouseScrollDelta)\b", RegexOptions.CultureInvariant);
        private static readonly Regex Assignment = new Regex(@"\b([A-Za-z_][A-Za-z0-9_]*)\s*=(?!=)[^;\r\n]*$", RegexOptions.CultureInvariant);
        private readonly ILookup<Type, MonoBehaviour> scriptsByType;
        private readonly Dictionary<MonoScript, string[]> legacyReads = new Dictionary<MonoScript, string[]>();
        private readonly ILookup<string, (string input, bool positive)> legacyBindings;

        internal InteractionDiscovery(GameObject[] roots)
        {
            scriptsByType = roots.SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true))
                .Where(script => script != null).ToLookup(script => script.GetType());
            legacyBindings = ReadLegacyBindings().ToLookup(binding => binding.action,
                binding => (binding.input, binding.positive), StringComparer.OrdinalIgnoreCase);
        }

        internal IEnumerable<MovementReplay> InputDeliveryChecks()
        {
            foreach (var owner in scriptsByType.SelectMany(group => group).Where(owner => owner.isActiveAndEnabled))
            {
                string path = owner.name;
                for (Transform parent = owner.transform.parent; parent != null; parent = parent.parent)
                    path = parent.name + "/" + path;

                if (owner is PlayerInput player && player.actions != null)
                {
                    foreach (var map in player.actions.actionMaps)
                        foreach (var binding in map.bindings)
                            if (!binding.isComposite && !string.IsNullOrWhiteSpace(binding.effectivePath))
                                yield return Delivery(path, $"{map.name}/{binding.action}", binding.effectivePath);
                }
                for (Type type = owner.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                {
                    foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        InputAction action = null;
                        if (field.FieldType == typeof(InputActionReference) && field.GetValue(owner) is InputActionReference reference && reference != null)
                            action = reference.action;
                        if (field.FieldType == typeof(InputAction))
                            action = field.GetValue(owner) as InputAction;
                        if (action == null) continue;
                        foreach (var binding in action.bindings)
                            if (!binding.isComposite && !string.IsNullOrWhiteSpace(binding.effectivePath))
                                yield return Delivery(path, action.name, binding.effectivePath);
                    }
                }

                var script = MonoScript.FromMonoBehaviour(owner);
                if (!SupportedSource(script)) continue;
                string source = Clean(script.text);
                foreach (Match match in DirectRead.Matches(source))
                {
                    string key = match.Groups[1].Success ? KeyCodeName(match.Groups[1].Value) : match.Groups[2].Value;
                    if (match.Groups[3].Success) key = "mouse " + match.Groups[3].Value;
                    int line = source.LastIndexOf('\n', match.Index);
                    var name = Assignment.Match(source.Substring(line + 1, match.Index - line - 1));
                    yield return Delivery(path, name.Success ? ObjectNames.NicifyVariableName(name.Groups[1].Value) : "Direct input", key);
                }
                foreach (Match match in PointerRead.Matches(source))
                    yield return Delivery(path, match.Groups[1].Value == "mouseScrollDelta" ? "Scroll wheel" : "Pointer movement",
                        match.Groups[1].Value == "mouseScrollDelta" ? "mouse scroll" : "mouse delta x");
                foreach (Match match in LegacyRead.Matches(source))
                {
                    string action = match.Groups[1].Value;
                    foreach (var binding in legacyBindings[action])
                    {
                        if (Direction(action, binding.positive) != null && !binding.input.StartsWith("joystick ", StringComparison.Ordinal))
                            continue;
                        var check = Delivery(path, action, binding.input);
                        if (binding.input == "mouse delta x" || binding.input == "mouse delta y")
                            check.legacyAxis = action;
                        yield return check;
                    }
                }
            }
        }

        internal string[] InputDiscoveryDiagnostics() => scriptsByType.SelectMany(group => group)
            .Where(owner => !owner.isActiveAndEnabled && HasInputEvidence(owner))
            .Select(owner => PathOf(owner) + " · " + owner.GetType().FullName +
                " — outside active capture scope: component disabled or object inactive. Re-run discovery when enabled; this is not a measured pass.")
            .Distinct().OrderBy(value => value, StringComparer.Ordinal).ToArray();

        private static bool HasInputEvidence(MonoBehaviour owner)
        {
            if(owner is PlayerInput || Fields(owner.GetType()).Any(field => field.FieldType == typeof(InputAction) || field.FieldType == typeof(InputActionReference))) return true;
            var script=MonoScript.FromMonoBehaviour(owner);
            if(script==null || !AssetDatabase.GetAssetPath(script).StartsWith("Assets/",StringComparison.Ordinal)) return false;
            string source=Clean(script.text);
            return DirectRead.IsMatch(source) || LegacyRead.IsMatch(source) || PointerRead.IsMatch(source);
        }

        internal static string UnresolvedRouteId(MovementReplay binding) => binding.targetPath + " · unresolved " + binding.name;

        internal IEnumerable<(string input, string camera, string attachment, string item, string placement, string removal)>
            DiscoverCarryProcedures()
        {
            var scripts = scriptsByType.SelectMany(group => group).ToArray();
            var inputs = InputDeliveryChecks().Where(binding => binding.backend == ReplayBackend.WindowsKeyboard).ToArray();
            foreach (var interactor in scripts)
            {
                string source = MonoScript.FromMonoBehaviour(interactor)?.text;
                if (string.IsNullOrEmpty(source) || !Regex.IsMatch(source, @"\bPhysics\s*\.\s*Raycast\s*\("))
                    continue;

                var calls = Regex.Matches(source,
                    @"\b(?<receiver>\w+)\s*\.\s*(?<method>\w+)\s*\(\s*(?<argument>\w+)\s*\)\s*;");
                var serialized = new SerializedObject(interactor);
                for (int i = 0; i < calls.Count; i++)
                {
                    var call = calls[i];
                    string receiver = call.Groups["receiver"].Value;
                    var declaration = Regex.Match(source, $@"(?m)^\s*(?:(?:private|public|protected|internal)\s+)?(?<type>\w+)\s+{Regex.Escape(receiver)}\s*;");
                    if (!declaration.Success)
                        continue;
                    var field = serialized.FindProperty(call.Groups["argument"].Value);
                    if (field?.propertyType != SerializedPropertyType.ObjectReference ||
                        field.objectReferenceValue is not Transform attachment)
                        continue;

                    var cameras = interactor.GetComponentsInChildren<Camera>(true);
                    var camera = cameras.Length == 1 ? cameras[0] : null;
                    var cameraRefs = serialized.GetIterator();
                    while (cameraRefs.NextVisible(true))
                        if (cameraRefs.propertyType == SerializedPropertyType.ObjectReference &&
                            cameraRefs.objectReferenceValue is Camera referencedCamera)
                            camera = referencedCamera;
                    if (camera == null)
                        continue;

                    var conditions = Regex.Matches(source, @"\bif\s*\(\s*\w+\.(?<input>\w+)");
                    var keys = conditions.Cast<Match>()
                        .Where(condition => condition.Index < call.Index)
                        .SelectMany(condition => inputs.Where(binding =>
                            binding.name == ObjectNames.NicifyVariableName(condition.Groups["input"].Value)))
                        .Select(binding => binding.input).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (keys.Length != 1)
                        continue;

                    string member = call.Groups["method"].Value;
                    foreach (var item in scripts)
                    {
                        if (!item.GetType().GetInterfaces().Any(contract => contract.Name == declaration.Groups["type"].Value) ||
                            !Regex.IsMatch(MonoScript.FromMonoBehaviour(item)?.text ?? "", $@"\b{Regex.Escape(member)}\s*\(\s*Transform\s+(?<carry>\w+)\s*\)\s*\{{[^}}]*\.\s*SetParent\s*\(\s*\k<carry>\s*\)"))
                            continue;
                        foreach (var collisionTarget in scripts)
                        {
                            string collisionSource = MonoScript.FromMonoBehaviour(collisionTarget)?.text;
                            if (string.IsNullOrEmpty(collisionSource))
                                continue;

                            var enter = ReadCollisionEvent(collisionSource, "OnCollisionEnter");
                            var exit = ReadCollisionEvent(collisionSource, "OnCollisionExit");
                            if (enter.eventName == null || exit.eventName == null ||
                                enter.tag != exit.tag)
                                continue;
                            string prefix = AnimationUtility.CalculateTransformPath(collisionTarget.transform, null) +
                                $" · {collisionTarget.GetType().Name}.";
                            yield return (keys[0], AnimationUtility.CalculateTransformPath(camera.transform, null),
                                AnimationUtility.CalculateTransformPath(attachment, null),
                                AnimationUtility.CalculateTransformPath(item.transform, null),
                                prefix + enter.eventName, prefix + exit.eventName);
                        }
                    }
                }
            }
        }

        private static (string eventName, string tag) ReadCollisionEvent(string source, string method)
        {
            var match = Regex.Match(source, $@"\b{method}\s*\([^)]*\)\s*\{{");
            if (!match.Success)
                return default;
            int end = match.Index + match.Length;
            int depth = 1;
            while (end < source.Length && depth > 0)
            {
                if (source[end] == '{') depth++;
                if (source[end] == '}') depth--;
                end++;
            }
            if (depth != 0)
                return default;
            string body = source.Substring(match.Index + match.Length, end - match.Index - match.Length - 1);
            var events = Regex.Matches(body, @"\b(\w+)\s*\?*\.\s*Invoke\s*\(");
            var tags = Regex.Matches(body, @"\bCompareTag\s*\(\s*""([^""]+)""");
            return events.Count == 1 && tags.Count == 1 ? (events[0].Groups[1].Value, tags[0].Groups[1].Value) : default;
        }

        internal ReportObservation[] DiscoverDirectProcedureCandidates()
        {
            var findings = new List<ReportObservation>();
            foreach (var owner in scriptsByType.SelectMany(group => group))
            {
                var script = MonoScript.FromMonoBehaviour(owner);
                if (script == null)
                    continue;
                string source = script.text;
                string path = AnimationUtility.CalculateTransformPath(owner.transform, null);
                var callbacks = Regex.Matches(source,
                    @"\b(?:void|IEnumerator)\s+(?<method>OnTrigger(?:Enter|Stay|Exit)2D|OnCollision(?:Enter|Stay|Exit)2D)\s*\([^)]*\)\s*\{");
                foreach (Match callback in callbacks)
                {
                    int bodyStart = callback.Index + callback.Length;
                    int end = bodyStart, depth = 1;
                    while (end < source.Length && depth > 0)
                    {
                        if (source[end] == '{') depth++;
                        if (source[end] == '}') depth--;
                        end++;
                    }
                    int line = source.Take(callback.Index).Count(character => character == '\n') + 1;
                    string evidence = $"{path} · {owner.GetType().Name}.{callback.Groups["method"].Value} · {AssetDatabase.GetAssetPath(script)} line {line}";
                    if (depth != 0)
                    {
                        findings.Add(new ReportObservation($"{evidence} · Unsupported source structure.", "untested"));
                        continue;
                    }
                    string body = source.Substring(bodyStart, end - bodyStart - 1);
                    var changes = Regex.Matches(body,
                        @"\b\w+(?:\.gameObject)?\.SetActive\s*\(\s*(?:true|false)\s*\)|\b\w+\s*(?:\+\+|--)|\b\w+\s*=\s*(?:true|false)\b|\b\w+\.Play\s*\(\s*""[^""]+""\s*\)");
                    string summary = changes.Count == 0 ? "No recognized direct outcome expression." :
                        string.Join(", ", changes.Cast<Match>().Select(match => match.Value));
                    findings.Add(new ReportObservation($"{evidence} · Candidate · {summary} Runtime verification pending; callback discovery alone does not establish a completed procedure.", "untested"));
                }
            }
            return findings.ToArray();
        }

        // Supported adapter: one tag guard around a flat OnTriggerEnter2D body.
        // More complex branches remain diagnostic rather than receiving inferred credit.
        private (string tag, string body) SimpleTrigger2D(MonoBehaviour owner, string source)
        {
            source = Regex.Replace(source, @"/\*[\s\S]*?\*/|//[^\r\n]*", "");
            var callback = Regex.Match(source, @"\bvoid\s+OnTriggerEnter2D\s*\(\s*Collider2D\s+(?<other>\w+)\s*\)\s*\{");
            if (!callback.Success) return default;
            int start = callback.Index + callback.Length, end = start, depth = 1;
            while (end < source.Length && depth > 0)
            {
                if (source[end] == '{') depth++;
                if (source[end] == '}') depth--;
                end++;
            }
            if (depth != 0) return default;
            string other = Regex.Escape(callback.Groups["other"].Value);
            var guard = Regex.Match(source.Substring(start, end - start - 1),
                @"^\s*if\s*\(\s*" + other + @"\.tag\s*==\s*(?<tag>""[^""]+""|[\w.]+)\s*\)\s*\{(?<body>[^{}]*)\}\s*$");
            if (!guard.Success || Regex.IsMatch(guard.Groups["body"].Value, @"\b(if|for|while|switch|return|throw|goto)\b")) return default;
            string expression = guard.Groups["tag"].Value;
            string tag = null;
            if (expression.StartsWith("\"", StringComparison.Ordinal)) tag = expression.Trim('"');
            else
            {
                int dot = expression.LastIndexOf('.');
                if (dot < 1) return default;
                string typeName = expression.Substring(0, dot), fieldName = expression.Substring(dot + 1);
                var types = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(typeName, false)).Where(type => type != null).ToArray();
                if (types.Length != 1) return default;
                var field = types[0].GetField(fieldName, BindingFlags.Public | BindingFlags.Static);
                if (field?.FieldType != typeof(string)) return default;
                if (field.IsLiteral) tag = field.GetRawConstantValue() as string;
                else
                {
                    // Read authored literals, never execute project static initializers in Edit Mode.
                    var tagScripts = MonoImporter.GetAllRuntimeMonoScripts().Where(candidate => candidate.GetClass() == types[0]).ToArray();
                    if (tagScripts.Length != 1) return default;
                    var literal = Regex.Match(tagScripts[0].text, @"\bstatic\s+(?:readonly\s+)?string\s+" + Regex.Escape(fieldName) + @"\s*=\s*""(?<value>[^""\\]+)""\s*;");
                    if (!literal.Success) return default;
                    tag = literal.Groups["value"].Value;
                }
            }
            return string.IsNullOrEmpty(tag) ? default : (tag, guard.Groups["body"].Value);
        }

        private readonly List<string> procedureDiscoveryDiagnostics = new List<string>();
        internal IEnumerable<string> ProcedureDiscoveryDiagnostics => procedureDiscoveryDiagnostics;

        private IEnumerable<(string Name, Func<List<GameplayProcedureTrace.OutcomeCheck>, IEnumerable<GameplayProcedureTrace.OutcomeCheck>> Scan)> ProcedureAdapters()
        {
            yield return ("State changes, contact, coroutine and repetition", _ => ScanStateChanges());
            yield return ("Persistent event hand-offs", _ => GenerateEventOutcomeChecks());
            yield return ("Callback and coroutine review", checks => GenerateReviewCandidates(checks));
        }

        private static bool SupportedSource(MonoScript script)
        {
            if (script == null) return false;
            string path = AssetDatabase.GetAssetPath(script);
            return path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal);
        }

        internal GameplayProcedureTrace.OutcomeCheck[] GenerateDirectOutcomeChecks()
        {
            procedureDiscoveryDiagnostics.Clear();
            var owners = scriptsByType.SelectMany(group => group).ToArray();
            procedureDiscoveryDiagnostics.Add($"Selected scene: {owners.Length} script components, {owners.Count(owner => SupportedSource(MonoScript.FromMonoBehaviour(owner)))} with inspectable Assets or Packages source.");
            procedureDiscoveryDiagnostics.Add("Outside this scan: other scenes, objects created only at runtime, uninstantiated prefabs, missing scripts and assemblies without source.");
            var checks = new List<GameplayProcedureTrace.OutcomeCheck>();
            foreach (var adapter in ProcedureAdapters())
            {
                var findings = adapter.Scan(checks).ToArray();
                checks.AddRange(findings);
                int review = findings.Count(check => check.tracking == TrackingMode.NeedsReview ||
                    check.observedDirection != 0 && !check.expectationReviewed);
                procedureDiscoveryDiagnostics.Add($"{adapter.Name} · {findings.Length - review} recognized definitions · {review} require review");
            }
            foreach (var check in checks.Where(check => !string.IsNullOrEmpty(check.methodTrigger)))
            {
                var owner = owners.FirstOrDefault(component => PathOf(component) == check.targetPath &&
                    component.GetType().FullName == check.component);
                foreach (string method in new[] { check.methodTrigger, check.completionMethod, check.repetition?.boundaryMethod }
                    .Where(value => !string.IsNullOrEmpty(value)).Distinct())
                    procedureDiscoveryDiagnostics.Add($"{check.targetPath} · {method} · " +
                        (owner != null && ProcedureMethodEvents.HasHook(owner.GetType(), method)
                            ? "Hook confirmed in current Editor assembly" : "Hook unavailable in current Editor assembly"));
            }
            return checks.GroupBy(check => check.trigger + "|" + check.targetPath + "|" + check.component + "|" + check.member + "|" + check.approachActorPath).Select(group => group.First()).ToArray();
        }

        private IEnumerable<GameplayProcedureTrace.OutcomeCheck> ScanStateChanges()
        {
            var checks = new List<GameplayProcedureTrace.OutcomeCheck>();
            foreach (var owner in scriptsByType.SelectMany(group => group))
            {
                var script = MonoScript.FromMonoBehaviour(owner);
                if (!SupportedSource(script))
                    continue;
                var contact = SimpleTrigger2D(owner, script.text);
                string executable = MaskCommentsAndStrings(script.text);
                foreach (Match change in Regex.Matches(executable, @"(?<![\w.])(?<field>\w+)\s*(?<operation>\+\+|--)\s*;"))
                {
                    string name = change.Groups["field"].Value;
                    var field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (field?.FieldType != typeof(int))
                        continue;
                    string path = AnimationUtility.CalculateTransformPath(owner.transform, null);
                    bool supportedContact = contact.body != null && Regex.Matches(executable, @"\b" + Regex.Escape(name) + @"\s*(?:\+\+|--)").Count == 1 &&
                        Regex.IsMatch(MaskCommentsAndStrings(contact.body), @"(?<![\w.])" + Regex.Escape(name) + @"\s*" + Regex.Escape(change.Groups["operation"].Value) + @"\s*;");
                    var method = DirectMutationMethod(owner.GetType(), executable, change.Index);
                    bool supportedMethod = method.name != null;
                    var generated = new GameplayProcedureTrace.OutcomeCheck
                    {
                        trigger = supportedContact ? $"{path} · {owner.GetType().Name}.OnTriggerEnter2D · tag {contact.tag}" :
                            supportedMethod ? $"{path} · {owner.GetType().Name}.{method.name}()" : $"Observed field change · {path} · {name}",
                        targetPath = path, targetBinding = ProcedureBindingAuthoring.Id(owner.gameObject), component = owner.GetType().FullName, member = name,
                        observedDirection = change.Groups["operation"].Value == "++" ? 1 : -1,
                        contactTag = supportedContact ? contact.tag : null,
                        methodTrigger = supportedMethod ? owner.GetType().FullName + "::" + method.name : null,
                        methodGuard = method.guard, methodGuardExpected = !method.negated,
                        expectationReviewed = supportedContact || supportedMethod,
                        sourceEvidence = $"{AssetDatabase.GetAssetPath(script)} · {change.Value} · {(supportedContact ? "Tag-filtered 2D contact and field transition" : supportedMethod ? "Observed method entry/exit and field transition. " + DirectCallSites(owner.GetType(), method.name) : "State observation only; unsupported execution pattern")}",
                        participants = new[] { new GameplayProcedureTrace.Participant { path = path, binding = ProcedureBindingAuthoring.Id(owner.gameObject),
                            requiredComponents = owner.GetType().FullName } }
                    };
                    ExtendProcedure(owner, script.text, change.Index, generated);
                    checks.Add(generated);
                    var repetition = DiscoverRepetition(owner, script.text, generated);
                    if (repetition != null) checks.Add(repetition);

                }
            }
            return checks;
        }

        private static (string name, string guard, bool negated) DirectMutationMethod(Type type, string source, int changeIndex)
        {
            foreach (Match declaration in Regex.Matches(source, @"\bvoid\s+(?<method>\w+)\s*\(\s*\)\s*\{"))
            {
                int start = declaration.Index + declaration.Length, end = start, depth = 1;
                while (end < source.Length && depth > 0) { if (source[end] == '{') depth++; if (source[end] == '}') depth--; end++; }
                if (depth != 0 || changeIndex < start || changeIndex >= end) continue;
                var method = type.GetMethod(declaration.Groups["method"].Value, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null);
                if (method == null || method.ReturnType != typeof(void) || method.IsGenericMethod) return default;
                var prefix = Regex.Match(source.Substring(start, changeIndex - start), @"^\s*(?:if\s*\(\s*(?<negated>!)?\s*(?<guard>\w+)\s*\)\s*\{\s*)?$");
                if (!prefix.Success) return default;
                string guard = prefix.Groups["guard"].Success ? prefix.Groups["guard"].Value : null;
                if (guard != null && type.GetField(guard, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.FieldType != typeof(bool)) return default;
                return (method.Name, guard, prefix.Groups["negated"].Success);
            }
            return default;
        }

        private static string DirectCallSites(Type receiver, string method)
        {
            var pattern = @"\bGetComponent\s*<\s*(?:" + Regex.Escape(receiver.Name) + "|" + Regex.Escape(receiver.FullName) +
                @")\s*>\s*\(\s*\)\s*\.\s*" + Regex.Escape(method) + @"\s*\(\s*\)";
            var sites = MonoImporter.GetAllRuntimeMonoScripts().Where(script => SupportedSource(script) &&
                Regex.IsMatch(MaskCommentsAndStrings(script.text), pattern)).Select(AssetDatabase.GetAssetPath).Distinct().ToArray();
            return sites.Length == 0 ? "No statically resolved GetComponent call site; method execution must be observed." :
                "Source call-site candidates (not runtime proof): " + string.Join(", ", sites);
        }

        internal static string MaskCommentsAndStrings(string source) => Regex.Replace(source,
            @"@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|/\*[\s\S]*?\*/|//[^\r\n]*",
            match => new string(' ', match.Length));

        internal static GameplayProcedureTrace.OutcomeCheck[] MergeOutcomeChecks(
            IEnumerable<GameplayProcedureTrace.OutcomeCheck> existing, IEnumerable<GameplayProcedureTrace.OutcomeCheck> generated)
        {
            var result = (existing ?? Array.Empty<GameplayProcedureTrace.OutcomeCheck>()).Where(check => check != null &&
                !(check.trigger?.StartsWith("Observed field change ·", StringComparison.Ordinal) == true &&
                  check.sourceEvidence?.StartsWith("Packages/", StringComparison.Ordinal) == true && !check.expectationReviewed)).ToList();
            var discovered = generated.ToArray();
            foreach (var old in result.Where(candidate => candidate.repetition?.enabled == true && !discovered.Any(item => SameOutcome(candidate, item))))
            {
                old.tracking = TrackingMode.NeedsReview; old.expectationReviewed = false;
                old.sourceEvidence += " Latest discovery could not support this repetition rule; review required. No automatic execution claim.";
            }
            foreach (var check in discovered)
            {
                int index = result.FindIndex(old => SameOutcome(old, check));
                if (index < 0 && check.discoveryId?.StartsWith("Event outcome ·", StringComparison.Ordinal) == true)
                    index = result.FindIndex(old => string.IsNullOrEmpty(old.targetBinding) && old.trigger == check.trigger && old.targetPath == check.targetPath &&
                        (old.component == check.component || check.component.EndsWith("." + old.component, StringComparison.Ordinal)) && old.member == check.member &&
                        (string.IsNullOrEmpty(check.approachActorPath) || string.IsNullOrEmpty(old.approachActorPath) || old.approachActorPath == check.approachActorPath));
                if (index >= 0 && !string.IsNullOrEmpty(check.approachTriggerPath) && string.IsNullOrEmpty(result[index].approachTriggerPath))
                {
                    result[index].approachTriggerPath = check.approachTriggerPath;
                    result[index].approachActorPath = check.approachActorPath;
                    result[index].approachActorBinding = check.approachActorBinding;
                    result[index].approachTriggerBinding = check.approachTriggerBinding;
                    result[index].requireTransition = check.requireTransition;
                    result[index].seconds = Math.Max(result[index].seconds, check.seconds);
                    result[index].sourceEvidence = check.sourceEvidence;
                }
                if (index < 0) result.Add(check);
                else if (check.repetition?.enabled == true && result[index].repetition?.enabled == true)
                {
                    check.repetition.minimumCycles = result[index].repetition.minimumCycles;
                    check.approvedRequirement = result[index].approvedRequirement;
                    result[index] = check;
                }
                else if (result[index].trigger?.StartsWith("Observed field change ·", StringComparison.Ordinal) == true &&
                    !result[index].expectationReviewed && (!string.IsNullOrEmpty(check.contactTag) || !string.IsNullOrEmpty(check.methodTrigger)))
                {
                    check.approvedRequirement = result[index].approvedRequirement;
                    result[index] = check;
                }
            }
            return result.ToArray();
        }

        private static bool SameOutcome(GameplayProcedureTrace.OutcomeCheck saved, GameplayProcedureTrace.OutcomeCheck discovered)
        {
            if (!string.IsNullOrEmpty(saved.targetBinding) && !string.IsNullOrEmpty(discovered.targetBinding))
                return saved.targetBinding == discovered.targetBinding && saved.component == discovered.component &&
                    saved.member == discovered.member && saved.triggerBinding == discovered.triggerBinding &&
                    saved.triggerMember == discovered.triggerMember && saved.methodTrigger == discovered.methodTrigger &&
                    saved.approachActorBinding == discovered.approachActorBinding &&
                    (saved.repetition?.enabled == true) == (discovered.repetition?.enabled == true);

            return !string.IsNullOrEmpty(discovered.discoveryId) ? saved.discoveryId == discovered.discoveryId :
                saved.targetPath == discovered.targetPath && saved.component == discovered.component && saved.member == discovered.member;
        }

        private static string KeyCodeName(string input)
        {
            if (input.StartsWith("Alpha", StringComparison.Ordinal) && input.Length == 6)
                return input.Substring(5);
            return input.StartsWith("Mouse", StringComparison.Ordinal) ? "mouse " + input.Substring(5) : input;
        }

        internal static MovementReplay Delivery(string path, string action, string input)
        {
            var check = new MovementReplay
            {
                name = action,
                targetPath = path,
                input = input,
                expectation = ReplayExpectation.InputDelivery,
                backend = input.StartsWith("<", StringComparison.Ordinal) ? ReplayBackend.InputSystem :
                    input.StartsWith("mouse ", StringComparison.OrdinalIgnoreCase) ? ReplayBackend.WindowsMouse : ReplayBackend.WindowsKeyboard,
                holdSeconds = 0.25f
            };
            if (!check.HasSupportedInputSyntax)
                check.backend = ReplayBackend.Unavailable;
            if (input.StartsWith("<Mouse>/delta", StringComparison.OrdinalIgnoreCase) ||
                input.StartsWith("<Mouse>/scroll", StringComparison.OrdinalIgnoreCase))
                check.controlValue = new Vector2(24, 24);
            return check;
        }

        internal IEnumerable<MovementReplay> ForTarget(Transform target, string path)
        {
            foreach (var owner in target.GetComponents<MonoBehaviour>().Where(c => c && c.isActiveAndEnabled))
            {
                var script = MonoScript.FromMonoBehaviour(owner);
                if (!SupportedSource(script)) continue;
                string source = Clean(script.text);
                foreach (var branch in DirectKeyBranches(source))
                    if (WritesUpwardVelocity(owner, source, branch.body))
                    {
                        var jump = Make(path, MovementAxis.VerticalUp, ReplayBackend.WindowsKeyboard, branch.input, true);
                        jump.impulseResponse = true;
                        yield return jump;
                    }
            }
            var local=new HashSet<MonoBehaviour>();FindLocalSources(target,local);
            bool continuous=local.Any(component=>
            {
                var script=MonoScript.FromMonoBehaviour(component);
                return script!=null && Regex.IsMatch(Clean(script.text),@"\b(?:Move|MovePosition|SimpleMove|velocity|linearVelocity)\b");
            });
            foreach(var binding in ForTargetBindings(target,path))
            {
                yield return binding;
                // Jump/vertical impulses and generic unknown effects do not imply stop-on-release.
                if(!continuous || binding.measure==MovementAxis.VerticalUp || binding.measure==MovementAxis.VerticalDown)continue;
                foreach(var phase in new[]{InteractionResponsePhase.Release,InteractionResponsePhase.Hold})
                {
                    var check=JsonUtility.FromJson<MovementReplay>(JsonUtility.ToJson(binding));
                    check.responsePhase=phase;check.name+=" · "+phase;yield return check;
                }
            }
        }

        private IEnumerable<MovementReplay> ForTargetBindings(Transform target, string path)
        {
            bool is2D = target.TryGetComponent<Rigidbody2D>(out _);
            var sources = new HashSet<MonoBehaviour>();
            FindLocalSources(target, sources);
            foreach (var script in sources.ToArray())
                for (Type type = script.GetType(); type != typeof(MonoBehaviour) && type != null; type = type.BaseType)
                    foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!typeof(MonoBehaviour).IsAssignableFrom(field.FieldType)) continue;
                        if (field.GetValue(script) is MonoBehaviour assigned && assigned != null && assigned.enabled)
                            sources.Add(assigned);
                        else if (scriptsByType[field.FieldType].Count() == 1)
                            sources.Add(scriptsByType[field.FieldType].First());
                    }

            foreach (var source in sources.OrderBy(source => source.GetType().FullName, StringComparer.Ordinal))
            {
                if (source is PlayerInput input && input.actions != null && !string.IsNullOrEmpty(input.defaultActionMap))
                {
                    var map = input.actions.FindActionMap(input.defaultActionMap);
                    if (map != null)
                        foreach (var replay in FromActions(map, path, is2D))
                            yield return replay;
                    continue;
                }

                var script = MonoScript.FromMonoBehaviour(source);
                if (script == null) continue;
                if (!legacyReads.TryGetValue(script, out string[] names))
                {
                    names = LegacyRead.Matches(script.text).Cast<Match>().Select(match => match.Groups[1].Value).Distinct().ToArray();
                    legacyReads.Add(script, names);
                }
                foreach (string action in names)
                    foreach (var binding in legacyBindings[action])
                    {
                        var direction = Direction(action, binding.positive);
                        if (direction == null) continue;
                        var replay = Make(path, direction.Value, ReplayBackend.WindowsKeyboard, binding.input, is2D);
                        if (replay.HasSupportedInputSyntax)
                            yield return replay;
                    }
            }
        }

        private static void FindLocalSources(Transform node, HashSet<MonoBehaviour> sources)
        {
            foreach (var script in node.GetComponents<MonoBehaviour>())
                if (script != null && script.enabled)
                    sources.Add(script);
            foreach (Transform child in node)
                if (!IsMover(child))
                    FindLocalSources(child, sources);
        }

        internal static bool IsMover(Transform node) =>
            node.TryGetComponent<CharacterController>(out _) || node.TryGetComponent<Rigidbody>(out _) ||
            node.TryGetComponent<Rigidbody2D>(out _) || node.GetComponent("NavMeshAgent") != null;

        private static IEnumerable<MovementReplay> FromActions(InputActionMap map, string path, bool is2D)
        {
            foreach (var action in map.actions)
            {
                var direction = Direction(action.name, true);
                if (direction == null) continue;
                foreach (var binding in action.bindings)
                {
                    if (binding.isComposite || string.IsNullOrWhiteSpace(binding.effectivePath)) continue;
                    var measurement = binding.isPartOfComposite ? Direction(binding.name, true) : direction;
                    if (measurement == null) continue;
                    var replay = Make(path, measurement.Value, ReplayBackend.InputSystem, binding.effectivePath, is2D);
                    if (!replay.HasSupportedInputSyntax) continue;
                    if (!binding.isPartOfComposite && direction == MovementAxis.GroundXZ && action.expectedControlType == "Vector2")
                    {
                        foreach (var stick in new[] { (Vector2.up, MovementAxis.Forward), (Vector2.down, MovementAxis.Backward),
                            (Vector2.left, MovementAxis.Left), (Vector2.right, MovementAxis.Right) })
                        {
                            var check = Make(path, stick.Item2, ReplayBackend.InputSystem, binding.effectivePath, is2D);
                            check.controlValue = stick.Item1;
                            yield return check;
                        }
                    }
                    else
                        yield return replay;
                }
            }
        }

        private static MovementReplay Make(string path, MovementAxis direction, ReplayBackend backend, string input, bool is2D) =>
            new MovementReplay
            {
                name = direction == MovementAxis.VerticalUp ? "Jump" : $"Move {direction}",
                targetPath = path,
                measure = is2D && direction == MovementAxis.Forward ? MovementAxis.VerticalUp :
                    is2D && direction == MovementAxis.Backward ? MovementAxis.VerticalDown :
                    is2D && direction == MovementAxis.GroundXZ ? MovementAxis.AnyDirection : direction,
                backend = backend,
                input = input
            };

        private static MovementAxis? Direction(string action, bool positive)
        {
            switch (Regex.Replace(action ?? "", "[ _-]", "").ToLowerInvariant())
            {
                case "jump": return MovementAxis.VerticalUp;
                case "horizontal": case "strafe": return positive ? MovementAxis.Right : MovementAxis.Left;
                case "vertical": return positive ? MovementAxis.Forward : MovementAxis.Backward;
                case "move": case "movement": case "locomotion": return MovementAxis.GroundXZ;
                case "forward": case "moveforward": case "up": return MovementAxis.Forward;
                case "back": case "backward": case "movebackward": case "down": return MovementAxis.Backward;
                case "moveleft": case "left": return MovementAxis.Left;
                case "moveright": case "right": return MovementAxis.Right;
                default: return null;
            }
        }

        internal static IEnumerable<(string action, string input, bool positive)> ReadLegacyBindings()
        {
            var manager = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset").FirstOrDefault();
            if (manager == null) yield break;
            using var input = new SerializedObject(manager);
            var axes = input.FindProperty("m_Axes");
            if (axes == null) yield break;
            for (int i = 0; i < axes.arraySize; i++)
            {
                var axis = axes.GetArrayElementAtIndex(i);
                string action = axis.FindPropertyRelative("m_Name").stringValue;
                int type = axis.FindPropertyRelative("type").intValue;
                int index = axis.FindPropertyRelative("axis").intValue;
                if (type == 1 && index >= 0 && index <= 2)
                    yield return (action, index == 0 ? "mouse delta x" : index == 1 ? "mouse delta y" : "mouse scroll", true);
                if (type == 2)
                    yield return (action, $"joystick axis {index + 1}", true);
                for (int button = 0; button < LegacyButtons.Length; button++)
                {
                    string key = axis.FindPropertyRelative(LegacyButtons[button]).stringValue;
                    if (!string.IsNullOrWhiteSpace(key))
                        yield return (action, key, button < 2);
                }
            }
        }
    }
}
