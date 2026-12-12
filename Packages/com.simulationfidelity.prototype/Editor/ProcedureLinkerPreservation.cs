using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

namespace SimulationFidelity
{
    public sealed class ProcedureLinkerPreservation : IUnityLinkerProcessor
    {
        public int callbackOrder => 0;
        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            var settings=AssetDatabase.LoadAssetAtPath<DevicePerformanceSettings>("Assets/Resources/"+DevicePerformanceSettings.ResourceName+".asset");
            if((report.summary.options & BuildOptions.Development)==0 || settings==null || !settings.armed ||
                !settings.testerLedProcedures&&!(settings.playerInteractions??Array.Empty<MovementReplay>()).Any(check=>(check?.responseStates?.Length??0)>0))return null;
            var xml=new StringBuilder("<linker><assembly fullname=\"SimulationFidelity.Runtime\" preserve=\"all\"/>");
            // Preserve reflected state/method metadata only in explicitly armed Development Builds.
            var names=(settings.procedureChecks??Array.Empty<GameplayProcedureTrace.OutcomeCheck>()).SelectMany(check=>
                new[]{check.component,check.eventGuardComponent}.Concat((check.participants??Array.Empty<GameplayProcedureTrace.Participant>()).Where(item=>item!=null).SelectMany(item=>
                    (item.requiredComponents??"").Split(',').Concat((item.references??Array.Empty<ProcedureReferenceRequirement>()).Where(r=>r!=null).Select(r=>r.component)))))
                .Concat((settings.interactionEffects??Array.Empty<InteractionEffect>()).SelectMany(effect=>new[]{effect.component,effect.expectedType,effect.method?.Split(new[]{"::"},StringSplitOptions.None)[0],effect.outcome?.component}))
                .Concat((settings.playerInteractions??Array.Empty<MovementReplay>()).Where(check=>check!=null)
                    .SelectMany(check=>check.responseStates??Array.Empty<InteractionStateRequirement>()).Where(state=>state!=null)
                    .SelectMany(state=>new[]{state.component,state.expectedType}))
                .Select(name=>name?.Trim()).Where(name=>!string.IsNullOrEmpty(name)).Distinct().ToArray();
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if(assembly.GetName().Name.StartsWith("Unity",StringComparison.Ordinal))continue;
                Type[] types;try{types=assembly.GetTypes();}catch(System.Reflection.ReflectionTypeLoadException error){types=error.Types.Where(type=>type!=null).ToArray();}
                var matches=types.Where(type=>names.Contains(type.FullName)||names.Contains(type.Name)).ToArray();
                if(matches.Length==0)continue;
                xml.Append("<assembly fullname=\"").Append(SecurityElement.Escape(assembly.GetName().Name)).Append("\">");
                foreach(var type in matches)xml.Append("<type fullname=\"").Append(SecurityElement.Escape(type.FullName)).Append("\" preserve=\"all\"/>");
                xml.Append("</assembly>");
            }
            xml.Append("</linker>");
            string path=Path.GetFullPath("Library/SimulationFidelity/procedural-link.xml");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,xml.ToString());return path;
        }
    }
}
