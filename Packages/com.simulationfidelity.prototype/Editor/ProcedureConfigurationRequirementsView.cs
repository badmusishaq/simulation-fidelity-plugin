using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimulationFidelity
{
    internal static class ProcedureConfigurationRequirementsView
    {
        private static readonly HashSet<GameplayProcedureTrace.Participant> expanded=new();
        internal static void Draw(GameplayProcedureTrace.Participant p)
        {
            bool open=EditorGUILayout.Foldout(expanded.Contains(p),$"Collision / reference rules ({p.collisions?.Length??0}/{p.references?.Length??0})",true);
            if(!open){expanded.Remove(p);return;}expanded.Add(p);
            using(new EditorGUI.IndentLevelScope())
            {
                foreach(var r in p.collisions??Array.Empty<ProcedureCollisionRequirement>())
                {
                    if(r==null)continue;
                    r.otherPath=EditorGUILayout.TextField("Collision partner path",r.otherPath);
                    r.dimension=(ProcedurePhysicsDimension)EditorGUILayout.EnumPopup("Physics",r.dimension);
                    r.mode=(ProcedureCollisionMode)EditorGUILayout.EnumPopup("Required collision mode",r.mode);
                    r.requireActiveObjects=EditorGUILayout.Toggle("Require active objects now",r.requireActiveObjects);
                    r.includeChildren=EditorGUILayout.Toggle("Include child colliders",r.includeChildren);
                    if(!string.IsNullOrEmpty(r.evidence))EditorGUILayout.LabelField(r.evidence,EditorStyles.wordWrappedMiniLabel);
                    if(GUILayout.Button("Remove collision requirement")){p.collisions=p.collisions.Where(x=>x!=r).ToArray();break;}
                }
                if(GUILayout.Button("Add collision requirement"))p.collisions=(p.collisions??Array.Empty<ProcedureCollisionRequirement>()).Append(new ProcedureCollisionRequirement()).ToArray();
                foreach(var r in p.references??Array.Empty<ProcedureReferenceRequirement>())
                {
                    if(r==null)continue;
                    r.component=EditorGUILayout.TextField("Reference owner component",r.component);
                    r.field=EditorGUILayout.TextField("Serialized field",r.field);
                    r.expectedTargetPath=EditorGUILayout.TextField("Expected scene object (optional)",r.expectedTargetPath);
                    r.requireEnabledTarget=EditorGUILayout.Toggle("Require active/enabled target",r.requireEnabledTarget);
                    if(!string.IsNullOrEmpty(r.evidence))EditorGUILayout.LabelField(r.evidence,EditorStyles.wordWrappedMiniLabel);
                    if(GUILayout.Button("Remove reference requirement")){p.references=p.references.Where(x=>x!=r).ToArray();break;}
                }
                if(GUILayout.Button("Add required reference"))p.references=(p.references??Array.Empty<ProcedureReferenceRequirement>()).Append(new ProcedureReferenceRequirement()).ToArray();
                EditorGUILayout.LabelField("These rules validate configured requirements, not every possible dependency. Collision checks establish supported pair eligibility, not that contact occurred.",EditorStyles.wordWrappedMiniLabel);
            }
        }
    }
}
