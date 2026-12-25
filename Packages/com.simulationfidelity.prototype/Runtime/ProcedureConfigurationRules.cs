using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimulationFidelity
{
    public enum ProcedurePhysicsDimension { ThreeD, TwoD }
    public enum ProcedureCollisionMode { Any, Contact, Trigger }
    [Serializable] public sealed class ProcedureCollisionRequirement
    {
        public string otherPath,otherBinding,evidence;
        public ProcedurePhysicsDimension dimension;
        public ProcedureCollisionMode mode;
        public bool requireActiveObjects;
        public bool includeChildren;
    }
    [Serializable] public sealed class ProcedureReferenceRequirement
    {
        public string component,field,expectedTargetPath,expectedTargetBinding,evidence;
        public bool requireEnabledTarget;
    }
    public static class ProcedureConfigurationRules
    {
        public static string[] Validate(Scene scene,GameObject item,GameplayProcedureTrace.Participant participant)
        {
            var issues=new List<string>();
            if(item==null||participant==null)return new[]{"Required configuration target is missing"};
            if((participant.requiredComponents??"").Split(',').Any(s=>s.Trim()=="Rigidbody2D"||s.Trim()==typeof(Rigidbody2D).FullName)&&
                item.TryGetComponent<Rigidbody2D>(out var body)&&!body.simulated)issues.Add(item.name+" requires Rigidbody2D.simulated = true");
            foreach(var c in (participant.requiredComponents??"").Split(',').Select(s=>s.Trim()))
                if(c=="Collider2D"||c==typeof(Collider2D).FullName||item.GetComponents<Collider2D>().Any(x=>x.GetType().Name==c||x.GetType().FullName==c))
                    if(item.GetComponents<Collider2D>().Where(x=>x.enabled).Any(x=>x.attachedRigidbody!=null&&!x.attachedRigidbody.simulated))
                        issues.Add(item.name+" requires Rigidbody2D.simulated = true for its required collider");
            foreach(var r in participant.references??Array.Empty<ProcedureReferenceRequirement>())ValidateReference(scene,item,r,issues);
            foreach(var r in participant.collisions??Array.Empty<ProcedureCollisionRequirement>())
            {
                var other=r==null?null:ProcedureSceneBindings.Resolve(scene,r.otherBinding,r.otherPath);
                if(other==null||other==item||r.requireActiveObjects&&(!item.activeInHierarchy||!other.activeInHierarchy))
                {issues.Add(item.name+" collision partner is missing, inactive, ambiguous or identical: "+r?.otherPath);continue;}
                bool compatible=r.dimension==ProcedurePhysicsDimension.TwoD?Compatible2D(item,other,r.mode,r.includeChildren):
                    r.dimension==ProcedurePhysicsDimension.ThreeD&&Compatible3D(item,other,r.mode,r.includeChildren);
                if(!compatible)issues.Add($"{participant.path} ↔ {r.otherPath}: no compatible {r.dimension} {r.mode} collider pair (check enabled colliders, bodies/simulation, trigger mode, layer matrix and ignored pairs)");
            }
            return issues.ToArray();
        }
        private static bool Mode(bool trigger,ProcedureCollisionMode mode)=>mode==ProcedureCollisionMode.Any||
            mode==ProcedureCollisionMode.Trigger&&trigger||mode==ProcedureCollisionMode.Contact&&!trigger;
        private static bool Compatible3D(GameObject a,GameObject b,ProcedureCollisionMode mode,bool children)=>
            Colliders<Collider>(a,children).Where(Shape3D).Any(x=>Colliders<Collider>(b,children).Where(Shape3D).Any(y=>
                Mode(x.isTrigger||y.isTrigger,mode)&&!Physics.GetIgnoreLayerCollision(x.gameObject.layer,y.gameObject.layer)&&!Physics.GetIgnoreCollision(x,y)&&
                (x.attachedRigidbody==null||x.attachedRigidbody.detectCollisions)&&(y.attachedRigidbody==null||y.attachedRigidbody.detectCollisions)&&
                (x.attachedRigidbody!=null||y.attachedRigidbody!=null||(x.isTrigger||y.isTrigger)&&(x is CharacterController||y is CharacterController))&&
                (x.attachedRigidbody==null||x.attachedRigidbody!=y.attachedRigidbody)&&
                (x.isTrigger||y.isTrigger||x.attachedRigidbody!=null&&!x.attachedRigidbody.isKinematic||y.attachedRigidbody!=null&&!y.attachedRigidbody.isKinematic)));
        private static T[] Colliders<T>(GameObject item,bool children) where T:Component=>children?item.GetComponentsInChildren<T>(true):item.GetComponents<T>();
        private static bool Compatible2D(GameObject a,GameObject b,ProcedureCollisionMode mode,bool children)=>
            Colliders<Collider2D>(a,children).Where(c=>c.enabled).Any(x=>Colliders<Collider2D>(b,children).Where(c=>c.enabled).Any(y=>
                Mode(x.isTrigger||y.isTrigger,mode)&&!Physics2D.GetIgnoreLayerCollision(x.gameObject.layer,y.gameObject.layer)&&!Physics2D.GetIgnoreCollision(x,y)&&
                (x.attachedRigidbody==null||x.attachedRigidbody.simulated)&&(y.attachedRigidbody==null||y.attachedRigidbody.simulated)&&
                (x.attachedRigidbody==null||x.attachedRigidbody!=y.attachedRigidbody)&&
                (Dynamic(x.attachedRigidbody)||Dynamic(y.attachedRigidbody)||
                    (x.isTrigger||y.isTrigger)&&(Kinematic(x.attachedRigidbody)||Kinematic(y.attachedRigidbody))||
                    Kinematic(x.attachedRigidbody)&&x.attachedRigidbody.useFullKinematicContacts||Kinematic(y.attachedRigidbody)&&y.attachedRigidbody.useFullKinematicContacts)));
        private static bool Dynamic(Rigidbody2D b)=>b!=null&&b.bodyType==RigidbodyType2D.Dynamic;
        private static bool Kinematic(Rigidbody2D b)=>b!=null&&b.bodyType==RigidbodyType2D.Kinematic;
        private static bool Shape3D(Collider c)=>c.enabled&&(!(c is CharacterController controller)||controller.detectCollisions)&&(!(c is MeshCollider mesh)||mesh.sharedMesh!=null&&
            (!mesh.isTrigger||mesh.convex)&&(mesh.attachedRigidbody==null||mesh.attachedRigidbody.isKinematic||mesh.convex));
        private static void ValidateReference(Scene scene,GameObject item,ProcedureReferenceRequirement r,List<string> issues)
        {
            string prefix=$"{item.name} required serialized reference {r?.component}.{r?.field}";
            if(r==null||string.IsNullOrWhiteSpace(r.component)||string.IsNullOrWhiteSpace(r.field))
            {issues.Add(prefix+" has an incomplete requirement");return;}
            var owners=item.GetComponents<Component>().Where(c=>c!=null&&(c.GetType().FullName==r.component||c.GetType().Name==r.component)).ToArray();
            if(owners.Length!=1||owners[0] is Behaviour behaviour&&!behaviour.enabled)
            {issues.Add(prefix+" owner is missing, ambiguous or disabled");return;}
            FieldInfo f=null;
            for(var type=owners[0].GetType();type!=null&&f==null;type=type.BaseType)
                f=type.GetField(r.field,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            if(f==null||f.IsNotSerialized||f.IsInitOnly||!f.IsPublic&&!f.IsDefined(typeof(SerializeField),true))
            {issues.Add(prefix+" is not a supported serialized field");return;}
            object value=f.GetValue(owners[0]);
            var values=value is IList list?list.Cast<object>().ToArray():new[]{value};
            if(values.Length==0){issues.Add(prefix+" collection is empty");return;}
            var expected=ProcedureSceneBindings.Resolve(scene,r.expectedTargetBinding,r.expectedTargetPath);
            foreach(var entry in values)
            {
                if(!(entry is UnityEngine.Object reference)||reference==null){issues.Add(prefix+" is missing or is not a supported Unity object reference");break;}
                var target=reference is GameObject go?go:(reference as Component)?.gameObject;
                if((!string.IsNullOrWhiteSpace(r.expectedTargetPath)||!string.IsNullOrEmpty(r.expectedTargetBinding))&&(expected==null||target!=expected))
                {issues.Add(prefix+" does not reference the unique expected object "+r.expectedTargetPath);break;}
                if(r.requireEnabledTarget&&(target==null||!target.activeInHierarchy||reference is Behaviour b&&!b.enabled||
                    reference is Collider collider&&!collider.enabled||reference is Collider2D collider2D&&!collider2D.enabled||
                    reference is Renderer renderer&&!renderer.enabled||reference is Rigidbody body&&!body.detectCollisions||
                    reference is Rigidbody2D body2D&&!body2D.simulated))
                {issues.Add(prefix+" target is inactive, disabled, non-simulated or not a scene object");break;}
            }
        }
    }
}
